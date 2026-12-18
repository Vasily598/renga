using System;
using System.Collections.Generic;
using System.Linq;
using Renga;

namespace RengaCutter
{
    internal sealed partial class ModelCut
    {
        // Renga creates a default rectangle before a new floor can be edited.
        // A spatial Opening touching that rectangle can lock the new baseline.
        // Reserve space for both the default geometry and the actual contours.
        private Placement2D stagingFrame;
        private Placement3D stagingOrigin;
        private bool outside;
        private void ReserveSpace()
        {
            operation="выбор свободного места за границами модели";
            var bounds=model.GetBoundingBox();
            var p=origin.Origin;
            var xs=S.Outline.Select(q=>q.X).Concat(new[]{p.X}).ToList();
            var ys=S.Outline.Select(q=>q.Y).Concat(new[]{p.Y}).ToList();
            double left=xs.Min(),right=xs.Max(),bottom=ys.Min(),top=ys.Max();
            const double margin=50000.0; // mm, clear of the default rectangle in all orientations
            var options=new[]{
                new Pt(Math.Max(bounds.MAX.X,right)+margin-left,0),
                new Pt(Math.Min(bounds.MIN.X,left)-margin-right,0),
                new Pt(0,Math.Max(bounds.MAX.Y,top)+margin-bottom),
                new Pt(0,Math.Min(bounds.MIN.Y,bottom)-margin-top)
            };
            var d=options.OrderBy(v=>Math.Max(xs.Max(x=>Math.Abs(x+v.X)),ys.Max(y=>Math.Abs(y+v.Y))))
                         .ThenBy(v=>v.Length).First();
            Need(!Double.IsNaN(d.Length) && !Double.IsInfinity(d.Length) && d.Length>=margin-0.001,
                "Не удалось определить границы модели для безопасного создания частей.");
            stagingOrigin=origin;
            stagingOrigin.Origin=new Point3D{X=p.X+d.X,Y=p.Y+d.Y,Z=p.Z};
            stagingFrame=XY;
            stagingFrame.Origin=Point(d);
            outside=true;
        }

        private List<Pt> WorldOutline(List<Pt> points)
        {
            if(!outside)return points;
            var shift=Point(stagingFrame.Origin);
            return points.Select(p=>p+shift).ToList();
        }

        private void RequireEmpty(Created added)
        {
            operation="проверка связей временной части ID "+added.Id;
            var deps=Dependents(Existing(added));
            Need(deps.Length==0,"К временной части привязались объекты ID "+String.Join(", ",deps)+".");
        }

        // A Renga Opening can affect several nearby floors. Reuse it when it
        // already cuts the correct finished half instead of making a duplicate.
        // Never infer ownership from geometric coincidence alone.
        private void BindOpenings(Created a,Created b)
        {
            operation="сопоставление связей с исходными проёмами";
            foreach(var owner in new[]{a,b})
                foreach(var link in Dependents(Existing(owner)))
                {
                    var c=children.FirstOrDefault(v=>v.Id==link && v.Type==EntityTypes.Opening);
                    Need(c!=null,"Непредусмотренная зависимость ID "+link+" у новой части ID "+owner.Id+".");
                    if(c.Data!=null)
                    {
                        var target=S.Plan.Left.Contains(c.Id)?a:b;
                        Need(owner==target && !c.ReusedBy.HasValue,"Проём ID "+link+" попал на другую часть.");
                        c.ReusedBy=owner.Id;
                    }
                    c.TemporaryHosts.Add(owner.Id);
                }
            CheckSource();
            CheckNew(a,first);
            CheckNew(b,second);
        }

        private void CheckAffected(Child c,IModelObject obj)
        {
            if(c.TemporaryHosts.Count==0){Exclusive(obj,id);return;}
            var o=obj as IOpeningParams;
            Need(o!=null && new HashSet<int>(o.GetAffectedObjectIds()??new int[0])
                .SetEquals(c.TemporaryHosts.Concat(new[]{id})),
                "Не совпали связи проёма ID "+c.Id+" с перекрытиями.");
        }

        private IEnumerable<Aperture> KeptOn(Created owner)
        {
            return children.Where(c=>c.ReusedBy==owner.Id).Select(c=>c.Opening)
                .Concat(staged.Where(c=>c.Host==owner.Id && c.Kept!=null).Select(c=>c.Kept.Opening));
        }

        // Acquire both interfaces and check that neither host is locked BEFORE
        // starting the operation that will replace the original.
        private Action Installation(Created a,Created b)
        {
            RequireEmpty(a);RequireEmpty(b);
            var left=Existing(a) as IBaseline2DObject;
            var right=Existing(b) as IBaseline2DObject;
            Need(left!=null && right!=null,"Недоступны контуры временных частей.");
            return delegate
            {
                operation="перенос готового контура ID "+a.Id+" на место";
                left.SetBaselineInCS(XY,first);
                operation="перенос готового контура ID "+b.Id+" на место";
                right.SetBaselineInCS(XY,second);
            };
        }
    }
}
