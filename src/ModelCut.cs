using System;
using System.Linq;
using System.Collections.Generic;
using Renga;

namespace RengaCutter
{
    internal enum Kind { Floor, Wall, Beam }

    internal sealed class Sketch
    {
        internal Kind Kind;
        internal List<Pt> Outline=new List<Pt>(), Path=new List<Pt>();
        internal double Length, Cut;
        internal Parts Parts;
        internal readonly List<Aperture> Voids=new List<Aperture>();
        internal VoidPlan Plan;
        internal void UpdateFloor()
        {
            Parts=null;Plan=null;
            if(Voids.Count==0)Parts=Geo.Split(Outline,Path);
            else {Plan=VoidPlan.Build(Outline,Path,Voids);Parts=Plan.Parts;}
        }
        internal string Summary;
    }

    internal sealed partial class ModelCut
    {
        private readonly IProject project;
        private readonly IModel model;
        private readonly IMath factory;
        private readonly int id,level;
        private readonly Guid key,type;
        private readonly Placement3D origin;
        private readonly double elevation;
        private readonly CopyData data;
        private readonly ICurve2D baseline;
        private readonly BeamAxis beam;
        private ICurve2D first,second;
        private int secondId;
        private Guid secondKey;
        private int committed;
        internal readonly Sketch S=new Sketch();
        private static readonly Placement2D XY=new Placement2D{xAxis=new Vector2D{X=1}};
        private static readonly Placement3D XYZ=new Placement3D{xAxis=new Vector3D{X=1},zAxis=new Vector3D{Z=1}};

        internal static void Need(bool valid,string message) { if(!valid)throw new InvalidOperationException(message); }
        internal static int[] Dependents(IModelObject item)
        {
            int[] ids;
            var host=item as IHostObject;
            if(host!=null) ids=host.GetDependentObjectIds();
            else if(item is IWallParams) ids=((IWallParams)item).GetDependentObjectIds();
            else if(item is IFloorParams) ids=((IFloorParams)item).GetDependentObjectIds();
            else throw new InvalidOperationException("Renga не предоставила список зависимых элементов. Разделение отменено.");
            return (ids??new int[0]).Where(n=>n!=item.Id).Distinct().ToArray();
        }

        private static Pt Point(Point2D p) { return new Pt(p.X,p.Y); }
        private static Point2D Point(Pt p) { return new Point2D{X=p.X,Y=p.Y}; }
        private static ICurve2D Base(IModelObject o)
        {
            var obj=o as IBaseline2DObject;
            Need(obj!=null,"У этого элемента нет редактируемой базовой линии.");
            var curve=obj.GetBaselineInCS(XY);
            Need(curve!=null,"Не удалось прочитать контур.");
            return curve;
        }

        private static void Segments(ICurve2D curve,List<Pt> points)
        {
            if(curve.Curve2DType==Curve2DType.Curve2DType_PolyCurve)
            {
                var poly=curve as IPolyCurve2D;
                Need(poly!=null,"Не удалось прочитать участки контура.");
                int n=poly.GetSegmentCount();
                for(int i=0;i<n;i++) Segments(poly.GetSegment(i),points);
                return;
            }
            Need(curve.Curve2DType==Curve2DType.Curve2DType_LineSegment,
                "В контуре перекрытия есть дуги. В этой версии поддерживаются прямые участки без замены дуг хордами.");
            Pt a=Point(curve.GetBeginPoint()), b=Point(curve.GetEndPoint());
            if(points.Count==0) points.Add(a);
            Need(points.Last().Near(a),"Контур перекрытия разомкнут.");
            points.Add(b);
        }

        private static List<Pt> Border(ICurve2D curve)
        {
            var p=new List<Pt>();
            Segments(curve,p);
            Need(p.Count>=4 && p[0].Near(p.Last()),"Для реза нужен замкнутый внешний контур.");
            p.RemoveAt(p.Count-1);
            return p;
        }

        private static void Guide(ICurve3D curve,List<Pt[]> lines)
        {
            if(curve is IPolyCurve3D)
            {
                var poly=(IPolyCurve3D)curve;
                int n=poly.GetSegmentCount();
                for(int i=0;i<n;i++) Guide(poly.GetSegment(i),lines);
                return;
            }
            Need(curve.Curve3DType==Curve3DType.Curve3DType_LineSegment,"Выберите прямые участки направляющей.");
            var a=curve.GetBeginPoint(); var b=curve.GetEndPoint();
            Need(Math.Abs(a.Z-b.Z)<0.001,"Для реза подходят только горизонтальные линии в плане.");
            lines.Add(new[]{new Pt(a.X,a.Y),new Pt(b.X,b.Y)});
        }

        internal ModelCut(IProject project,IMath math,IModelObject item,List<IModelObject> lines)
        {
            this.project=project; model=project.Model; factory=math;
            id=item.Id; key=item.UniqueId; type=item.ObjectType;
            Need(!item.Pinned,"Элемент закреплён. Снимите закрепление в Renga перед разделением.");
            var lev=item as ILevelObject;
            Need(lev!=null,"Элемент не связан с уровнем.");
            level=lev.LevelId; elevation=lev.ElevationAboveLevel;
            origin=lev.GetPlacement().Placement;
            if(type!=EntityTypes.Beam)
            {
                Need(Math.Abs(origin.zAxis.Z-1)<1e-8 && Math.Abs(origin.zAxis.X)+Math.Abs(origin.zAxis.Y)<1e-8,
                    "Наклонное размещение объекта не поддерживается.");
                baseline=Base(item);
            }
            if(type==EntityTypes.Beam)
            {
                Need(lines.Count==0,"Для поперечного реза выделите только балку.");
                beam=new BeamAxis(item,S);
            }
            else if(type==EntityTypes.Wall)
            {
                Need(lines.Count==0,"Для поперечного реза выделите только стену.");
                S.Kind=Kind.Wall;
                Need(!baseline.IsClosed(),"На замкнутой стене для двух частей нужно два разреза.");
                S.Length=baseline.GetLength();
                Need(S.Length>=2 && S.Length<=1e10,"Недопустимая длина стены.");
                int n=baseline.Curve2DType==Curve2DType.Curve2DType_LineSegment?1:256;
                for(int i=0;i<=n;i++)S.Outline.Add(Along(baseline, S.Length*i/n));
                S.Cut=S.Length/2;
            }
            else
            {
                Need(type==EntityTypes.Floor,"Выберите стену, балку или перекрытие.");
                S.Kind=Kind.Floor;
                S.Outline=Border(baseline); Geo.ValidateFloor(S.Outline);
                var pieces=new List<Pt[]>();
                foreach(var line in lines)
                {
                    var obj=line as IBaseline3DObject;
                    Need(obj!=null,"Renga не предоставила геометрию линии. Задайте рез мышью в окне плагина.");
                    Guide(obj.GetBaselineInCS(XYZ),pieces);
                }
                S.Path=Geo.Join(pieces);
                ReadApertures(item);
            }
            data=new CopyData(project,item);
            S.Summary="ID "+id+"    •    Свойств "+data.Count+(data.LayerCount>0?"    •    Слоёв "+data.LayerCount:"");
            if(S.Voids.Count>0)S.Summary+="    •    Вырезов "+S.Voids.Count;
        }

        private static Pt Along(ICurve2D c,double d)
        {
            if(d<=0)return Point(c.GetBeginPoint());
            if(d>=c.GetLength())return Point(c.GetEndPoint());
            return Point(c.GetPointOn(c.GetParameterAtDistance(c.MinParameter,d,1)));
        }

        private ICurve2D Polygon(List<Pt> p)
        {
            var curves=new ICurve2D[p.Count];
            for(int i=0;i<p.Count;i++)curves[i]=factory.CreateLineSegment2D(Point(p[i]),Point(p[(i+1)%p.Count]));
            var shape=factory.CreateCompositeCurve2D(curves);
            Need(shape!=null && shape.IsClosed(),"Renga не смогла замкнуть полученный контур.");
            return shape;
        }

        private void Prepare()
        {
            if(beam!=null){beam.Prepare(S.Cut);return;}
            if(S.Kind==Kind.Floor)
            {
                S.UpdateFloor();
                first=WithArcs(S.Parts.A); second=WithArcs(S.Parts.B);
            }
            else
            {
                Need(S.Cut>=1 && S.Length-S.Cut>=1,"Отступите от обоих концов хотя бы на 1 мм.");
                double t=baseline.GetParameterAtDistance(baseline.MinParameter,S.Cut,1);
                first=baseline.GetTrimmed(baseline.MinParameter,t,1);
                second=baseline.GetTrimmed(t,baseline.MaxParameter,1);
                Need(first!=null && second!=null && Math.Abs(first.GetLength()-S.Cut)<0.001 &&
                    Math.Abs(second.GetLength()-(S.Length-S.Cut))<0.001 &&
                    Point(first.GetEndPoint()).Near(Point(second.GetBeginPoint()),0.001),
                    "Renga не подтвердила длины участков стены.");
                var joint=Point(first.GetEndPoint());
                var before=joint-Along(first,first.GetLength()-0.01);
                var after=Along(second,0.01)-joint;
                Need(before.Dot(after)>0.999999*before.Length*after.Length,
                    "В месте излома нет общего перпендикуляра. Перенесите точку внутрь одного участка стены.");
            }
        }

        private static void VerifyShape(ICurve2D actual,ICurve2D expected,bool floor)
        {
            const double tol=0.001;
            Need(actual!=null && expected!=null,"Renga не вернула базовую линию.");
            double length=actual.GetLength(),reference=expected.GetLength();
            Need(Math.Abs(length-reference)<tol,"Не совпала длина базовой линии. Ожидалось "+
                reference.ToString("0.###")+" мм, получено "+length.ToString("0.###")+" мм.");
            if(!floor)
            {
                for(int i=0;i<=8;i++)
                    Need(Along(actual,actual.GetLength()*i/8).Near(Along(expected,expected.GetLength()*i/8),tol),
                         "Положение или направление стены изменилось.");
                return;
            }
            var a=Border(actual); var b=Border(expected);
            // The host can rotate, reverse or simplify a closed polygon on Apply.
            // Compare all corners in cyclic order in either direction, never just area.
            FloorSkin.Simplify(a,tol/4);
            FloorSkin.Simplify(b,tol/4);
            int start=a.FindIndex(p=>p.Near(b[0],tol));
            Need(a.Count==b.Count && start>=0,"Изменились углы контура. Ожидалось "+b.Count+
                ", получено "+a.Count+".");
            bool forward=true,backward=true;
            for(int i=0;i<b.Count;i++)
            {
                forward&=a[(start+i)%a.Count].Near(b[i],tol);
                backward&=a[(start-i+a.Count)%a.Count].Near(b[i],tol);
            }
            Need(forward || backward,"Положение углов контура не совпало с эскизом.");
        }

        private void CheckWholeShape(IModelObject obj)
        {
            if(beam!=null)beam.CheckOriginal(obj);
            else VerifyShape(Base(obj),baseline,S.Kind==Kind.Floor);
        }

        private void Check(IModelObject obj,Piece part)
        {
            var lev=(ILevelObject)obj;
            // On an inclined beam Renga may move the local origin to the new
            // start point. The full 3D axis and profile offsets determine height.
            Need(lev.LevelId==level && ((beam!=null && part!=Piece.Whole) || Math.Abs(lev.ElevationAboveLevel-elevation)<0.001),
                "Не совпали уровень или высотная отметка.");
            if(part==Piece.Whole)CheckWholeShape(obj);
            else if(beam!=null)beam.CheckPart(obj,part==Piece.First);
            else VerifyShape(Base(obj),part==Piece.First?first:second,S.Kind==Kind.Floor);
            data.Check(obj,part);
        }

        internal IModelObject Current()
        {
            var item=model.GetObjects().GetById(id);
            Need(item!=null && item.UniqueId==key && item.ObjectType==type,"Исходный объект изменился.");
            return item;
        }

        private void Verify(IModelObject a,IModelObject b)
        {
            Need(a!=null && b!=null && a.Id==id && b.Id==secondId && a.UniqueId==key && b.UniqueId!=key,
                "Не удалось получить обе части.");
            Check(a,Piece.First);
            Check(b,Piece.Second);
        }

        private void Change(Action run)
        {
            Need(!project.HasActiveOperation(),"В проекте уже открыта операция.");
            var op=project.StartOperationWithUndo(model.Id);
            Need(op!=null,"Renga не разрешила начать операцию.");
            try
            {
                run();
                op.Apply();
                committed++;
            }
            catch(Exception error)
            {
                try { op.Rollback(); }
                catch(Exception rollback)
                {
                    throw new InvalidOperationException("Не удалось подтвердить откат. "+rollback.Message,error);
                }
                throw;
            }
        }

        private IModelObject Other()
        {
            var target=model.GetObjects().GetById(secondId);
            Need(target!=null && target.Id==secondId && secondId!=id && target.ObjectType==type,
                "Вторая часть не найдена в модели.");
            Guid targetKey=target.UniqueId;
            Need(targetKey!=Guid.Empty && targetKey!=key && (secondKey==Guid.Empty || secondKey==targetKey),
                "Не удалось подтвердить идентификатор новой части.");
            secondKey=targetKey;
            return target;
        }

        private static string Explain(Exception error)
        {
            var cause=error.GetBaseException();
            return error.Message+(cause is InvalidOperationException ? "" :
                "\n"+cause.GetType().Name+"  0x"+cause.HResult.ToString("X8"));
        }

        // Never undo an unrelated edit. Remove only our own new object, only if the
        // original is still whole and neither ownership nor dependencies have changed.
        private string DiscardExtra()
        {
            if(secondKey==Guid.Empty)
                return "Не удалось проверить вторую часть. Проверьте в модели ID "+secondId+".";
            try
            {
                Need(!project.HasActiveOperation(),"Операция осталась открытой.");
                var original=Current();
                CheckWholeShape(original);
                var editable=Other();
                Need(!editable.Pinned && Dependents(editable).Length==0,"У новой части появились зависимости или закрепление.");
                Change(()=>model.DeleteObjectByUniqueId(secondKey));
                var ids=model.GetObjects().GetIds();
                Need(ids!=null && !ids.Contains(secondId) && ids.Contains(id),"Renga не подтвердила удаление временного объекта.");
                CheckWholeShape(Current());
                return (beam==null?"Исходный контур сохранён.":"Исходная ось сохранена.")+" Временная часть удалена.";
            }
            catch(Exception error)
            {
                return "Проверьте оба объекта, ID "+id+" и "+secondId+". Не удалось подтвердить восстановление.\n"+Explain(error);
            }
        }

        internal int[] Execute()
        {
            Need(!project.HasActiveOperation(),"Завершите текущую команду Renga.");
            var item=Current();
            Need(!item.Pinned,"Элемент закреплён.");
            Check(item,Piece.Whole);
            try {Prepare();}
            catch(Exception e)
            {
                if(S.Voids.Count==0)throw;
                throw new InvalidOperationException("Не удалось сформировать контуры реза. Модель не изменена.\n"+Explain(e),e);
            }
            if(S.Voids.Count>0)return ExecuteWithVoids();
            var deps=Dependents(item);
            if(deps.Length>0)throw new Blocked(deps);
            if(beam!=null)data.FirstEnd(item);
            var args=model.CreateNewEntityArgs();
            args.TypeId=type; args.HostObjectId=level; args.Placement3D=origin;
            data.SetCreationStyle(args);
            string stage="создание второй части";
            bool geometryApplied=false;
            try
            {
                // Only read Id on the uncommitted object. Its parameter providers
                // may still be unavailable until Apply and a fresh GetById.
                Change(delegate {
                    var added=model.CreateObject(args);
                    Need(added!=null,"Renga не создала вторую часть.");
                    secondId=added.Id;
                    Need(secondId!=id,"Renga не создала отдельный объект.");
                });
                stage="повторное чтение созданного объекта";
                var fresh=Other();
                Need(((ILevelObject)fresh).LevelId==level,"Новая часть создана на другом уровне.");
                if(beam!=null)
                {
                    stage="перенос сечения балки";
                    var profile=data.Plan(fresh,true,true);
                    if(profile.Count>0)Change(delegate {foreach(var write in profile)write();});
                }

                foreach(bool styles in new[]{true,false})
                {
                    stage=styles?"сравнение материала и стилей":"сравнение параметров и свойств";
                    var changes=data.Plan(Other(),styles);
                    if(changes.Count==0)continue;
                    stage=styles?"применение материала и стилей":"запись изменений";
                    Change(delegate {foreach(var write in changes)write();});
                }

                stage="проверка свойств второй части";
                var other=Other();
                data.Check(other,Piece.Second);
                stage="повторная проверка исходного объекта";
                var original=Current();
                Need(!original.Pinned,"Исходный элемент закреплён.");
                Check(original,Piece.Whole);
                deps=Dependents(original);
                if(deps.Length>0)throw new Blocked(deps);
                if(beam!=null)
                {
                    Need(!other.Pinned,"Вторая часть балки закреплена.");
                    deps=Dependents(other);
                    if(deps.Length>0)throw new Blocked(deps);
                }

                // Apply both contours together. A getter inside the operation can
                // still return the preceding, committed shape.
                stage=beam==null?"задание контура второй части":"подготовка торцов балки";
                Action trim=beam==null?null:data.FirstEnd(original);
                Change(delegate {
                    if(beam!=null)
                    {
                        stage="задание оси второй части балки";
                        beam.Set(other,false);
                        stage="установка поперечного торца первой части";
                        trim();
                        stage="задание оси первой части балки";
                        beam.Set(original,true);
                        stage="применение реза балки";
                        return;
                    }
                    ((IBaseline2DObject)other).SetBaselineInCS(XY,second);
                    stage="установка первого контура";
                    ((IBaseline2DObject)original).SetBaselineInCS(XY,first);
                    stage="применение контуров";
                });
                geometryApplied=true;
                stage="сверка готовых частей";
                Verify(Current(),Other());
                return new[]{id,secondId};
            }
            catch(Exception e)
            {
                string note="Этап — "+stage+".\n"+Explain(e);
                if(geometryApplied)
                    throw new InvalidOperationException("Renga применила рез, но проверка не пройдена. Проверьте ID "+
                        id+" и "+secondId+". Для отмены всей команды нужно шагов Ctrl+Z — "+committed+".\n"+note,e);
                if(committed==0)
                    throw new InvalidOperationException("Не удалось создать вторую часть.\n"+note,e);
                string cleanup=DiscardExtra();
                if(e is Blocked)
                {
                    ((Blocked)e).Recovery=cleanup;
                    throw;
                }
                throw new InvalidOperationException("Разделение не выполнено. "+note+"\n\n"+cleanup,e);
            }
        }
    }

    internal sealed class Blocked:Exception
    {
        internal readonly int[] Ids;
        internal string Recovery;
        internal string Reason;
        internal Blocked(int[] ids) {Ids=ids;}
    }
}
