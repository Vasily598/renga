using System;
using System.Collections.Generic;
using System.Linq;
using Renga;

namespace RengaCutter
{
    internal sealed partial class ModelCut
    {
        private sealed class Child
        {
            internal int Id,Style;
            internal Guid Type,Key;
            internal Placement3D? Placement;
            internal double Area,Perimeter;
            internal Aperture Opening;
            internal ICurve2D Native;
            internal CopyData Data;
            internal Pt? Anchor;
            internal int? ReusedBy;
            internal readonly HashSet<int> TemporaryHosts=new HashSet<int>();
        }
        private readonly List<Child> children=new List<Child>();
        private FloorSkin skin;
        private static bool IsCutout(IModelObject o)
        {
            return o!=null && !o.Pinned && (o.ObjectType==EntityTypes.Hole||o.ObjectType==EntityTypes.Opening);
        }
        private static void Exclusive(IModelObject o,int host)
        {
            var opening=o as IOpeningParams;
            if(o.ObjectType==EntityTypes.Opening)
            {
                Need(opening!=null,"Не удалось проверить связи проёма "+o.Id+".");
                var affected=opening.GetAffectedObjectIds();
                Need(affected!=null && affected.Contains(host) && affected.All(x=>x==host),
                    "Проём "+o.Id+" влияет на другие объекты или не подтверждена его связь с перекрытием.");
            }
        }
        private static double ReadMeasure(IModelObject o,Guid field,bool area)
        {
            var fields=o.GetQuantities();
            if(fields==null || !fields.Contains(field))return 0;
            var q=fields.Get(field);
            if(q==null || !q.HasValue())return 0;
            return area?q.AsArea(AreaUnit.AreaUnit_Millimeters2):q.AsLength(LengthUnit.LengthUnit_Millimeters);
        }
        private Child Inspect(IModelObject o)
        {
            Need(IsCutout(o),"Зависимый объект не является свободным отверстием или проёмом.");
            Exclusive(o,id);
            var child=new Child{Id=o.Id,Key=o.UniqueId,Type=o.ObjectType,
                Area=ReadMeasure(o,Quantities.Area,true),Perimeter=ReadMeasure(o,Quantities.Perimeter,false)};
            Need(child.Key!=Guid.Empty,"Неизвестный идентификатор отверстия.");
            var pos=o as ILevelObject;
            if(pos!=null)
            {
                var placement=pos.GetPlacement().Placement;
                child.Placement=placement;
                child.Anchor=new Pt(placement.Origin.X,placement.Origin.Y);
            }
            var baseline=o as IBaseline2DObject;
            if(baseline!=null && o.ObjectType==EntityTypes.Opening)
            {
                child.Native=baseline.GetBaselineInCS(XY);
                if(child.Native!=null)
                {
                    child.Anchor=Point(child.Native.GetBeginPoint());
                    if(child.Area<=0)
                    {
                        var arc=child.Native as IArc2D;
                        if(arc!=null && arc.IsCircular() && child.Native.IsClosed())child.Area=Math.PI*Math.Pow(arc.GetRadius(),2);
                        else child.Area=Math.Abs(Geo.Area(Border(child.Native)));
                    }
                }
            }
            if(o.ObjectType==EntityTypes.Hole)
            {
                var style=o.GetParameters().Get(Parameters.HoleStyleId);
                if(style!=null && style.HasValue)child.Style=style.GetIntValue();
            }
            return child;
        }

        private static Aperture Fit(Child c,List<Pt> ring,double tol)
        {
            var shape=FloorSkin.Describe(c.Id,ring,tol,c.Area,c.Perimeter);
            if(c.Native==null)return shape;
            if(shape.Radius>0)
            {
                var arc=c.Native as IArc2D;
                if(arc!=null && arc.IsCircular() && c.Native.IsClosed())
                {
                    var precise=Aperture.Circle(c.Id,Point(arc.GetCenter()),arc.GetRadius());
                    Need(FloorSkin.Match(precise,ring,2*tol),"Положение круглого проёма изменилось.");
                    return precise;
                }
                double length=c.Native.GetLength();
                for(int i=0;i<20;i++)
                    Need(Math.Abs((Along(c.Native,i*length/20)-shape.Center).Length-shape.Radius)<2*tol,
                        "Форма проёма не совпала с отверстием в перекрытии.");
            }
            else
            {
                var native=Border(c.Native);
                Need(FloorSkin.Matches(native,ring,tol),"Контур проёма не совпал с границами выреза.");
                shape.Ring=native;
            }
            return shape;
        }
        private void ReadApertures(IModelObject source)
        {
            var deps=Dependents(source);
            if(deps.Length==0)return;
            var collection=model.GetObjects();
            var bad=deps.Where(n=>!IsCutout(collection.GetById(n))).ToArray();
            if(bad.Length!=0)throw new Blocked(bad){Reason="Перенос возможен только для незакреплённых сквозных проёмов и отверстий."};
            try
            {
                foreach(int n in deps)children.Add(Inspect(collection.GetById(n)));
                skin=FloorSkin.Read(project,new Dictionary<int,List<Pt>>{{id,S.Outline}})[id];
                Need(FloorSkin.Matches(skin.Outer,S.Outline,skin.Tol),"Внешний край вырезан или изменён примыканием. Рез отменён.");
                Need(skin.Rings.Count==deps.Length,"Число сквозных контуров не совпадает с числом зависимых объектов.");
                var rings=skin.Rings.ToList();
                foreach(var c in children.OrderByDescending(x=>x.Native!=null).ThenByDescending(x=>x.Anchor.HasValue))
                {
                    var matches=new Dictionary<List<Pt>,Aperture>();
                    foreach(var r in rings)
                    {
                        try {matches.Add(r,Fit(c,r,skin.Tol));}
                        catch(InvalidOperationException){ }
                    }
                    if(matches.Count>1 && c.Anchor.HasValue)
                    {
                        var pt=c.Anchor.Value;
                        matches=matches.Where(m=>Geo.Inside(m.Key,pt) || FloorSkin.EdgeDistance(m.Key,pt)<skin.Tol*2)
                            .ToDictionary(m=>m.Key,m=>m.Value);
                    }
                    Need(matches.Count==1,"Невозможно однозначно сопоставить вырез "+c.Id+" с его формой. Проверьте профиль и расположение.");
                    c.Opening=matches.First().Value;
                    rings.Remove(matches.First().Key);
                    S.Voids.Add(c.Opening);
                }
            }
            catch(Exception e){throw new Blocked(deps){Reason=e.Message};}
        }

        private ICurve2D WithArcs(List<Pt> points)
        {
            if(S.Plan==null || S.Plan.Rounds.Count==0)return Polygon(points);
            var segments=new List<ICurve2D>();
            for(int i=0;i<points.Count;)
            {
                var p=points[i];var next=points[(i+1)%points.Count];
                var arc=S.Plan.Rounds.FirstOrDefault(r=>(p.Near(r[0])&&next.Near(r[1])) ||
                    (p.Near(r.Last())&&next.Near(r[r.Count-2])));
                if(arc==null)
                {
                    segments.Add(factory.CreateLineSegment2D(Point(p),Point(next)));i++;continue;
                }
                int last=i+arc.Count-1;
                Need(last<points.Count,"Ошибка размещения дуги на контуре.");
                segments.Add(factory.CreateArc2DByThreePoints(Point(p),Point(arc[arc.Count/2]),Point(points[last])));
                i=last;
            }
            Need(segments.All(c=>c!=null),"Renga не создала сегмент с дугой.");
            var result=factory.CreateCompositeCurve2D(segments.ToArray());
            Need(result!=null && result.IsClosed(),"Не удалось замкнуть контур с вырезом.");
            return result;
        }
        private static void MatchCurve(ICurve2D actual,ICurve2D expected)
        {
            double len=expected.GetLength();
            Need(actual.IsClosed() && Math.Abs(actual.GetLength()-len)<0.002,"Не совпала длина контура после записи.");
            // Renga can rotate a closed curve's starting point on commit.
            var start=actual.PointProjection(expected.GetBeginPoint());
            for(int i=0;i<48;i++)
            {
                Pt p=Along(expected,len*i/48);
                if(i==0)Need(Point(actual.GetPointOn(start)).Near(p,0.002),"Начало контура сместилось.");
                else Need(Point(actual.GetPointOn(actual.PointProjection(Point(p)))).Near(p,0.002),
                    "Контур перекрытия изменился при записи.");
            }
        }
    }
}
