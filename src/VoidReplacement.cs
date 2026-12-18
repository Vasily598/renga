using System;
using System.Collections.Generic;
using System.Linq;
using Renga;

namespace RengaCutter
{
    internal sealed partial class ModelCut
    {
        // Cannot update the baseline of a host with children. Stage and verify both
        // replacements before retiring the original family in one undoable operation.
        private sealed class Created
        {
            internal int Id,Host;
            internal Guid Key,Type;
            internal Child Kept;
        }
        private readonly List<Created> staged=new List<Created>();
        private IModelObject Existing(Created added)
        {
            var obj=model.GetObjects().GetById(added.Id);
            Need(obj!=null && obj.Id==added.Id && obj.UniqueId==added.Key && obj.ObjectType==added.Type &&
                !obj.Pinned && added.Key!=Guid.Empty && added.Key!=key,"Невозможно повторно проверить новый объект "+added.Id+".");
            return obj;
        }

        private Created Create(INewEntityArgs args,Guid objectType,int host,Child source)
        {
            var item=new Created{Type=objectType,Host=host,Kept=source};
            Change(delegate{
                var obj=model.CreateObject(args);
                Need(obj!=null,"Renga не создала новый объект.");
                item.Id=obj.Id;
                Need(item.Id!=id && children.All(c=>c.Id!=item.Id) && !staged.Any(c=>c.Id==item.Id),
                    "Renga не присвоила отдельный идентификатор.");
            });
            staged.Add(item);
            var fresh=model.GetObjects().GetById(item.Id);
            Need(fresh!=null && fresh.Id==item.Id && fresh.ObjectType==objectType,"Новый объект не найден.");
            item.Key=fresh.UniqueId;
            Need(item.Key!=Guid.Empty && item.Key!=key && children.All(c=>c.Key!=item.Key) &&
                !staged.Any(x=>x!=item && x.Key==item.Key),"Не подтверждён идентификатор нового объекта.");
            return item;
        }
        private void Transfer(Created item,CopyData snapshot)
        {
            foreach(bool styles in new[]{true,false})
            {
                var work=snapshot.Plan(Existing(item),styles);
                if(work.Count!=0)Change(delegate{foreach(var action in work)action();});
            }
            snapshot.Check(Existing(item));
        }
        private string operation;
        private Created NewFloor(ICurve2D shape)
        {
            operation="создание перекрытия";
            var args=model.CreateNewEntityArgs();
            args.TypeId=EntityTypes.Floor;args.HostObjectId=level;args.Placement3D=stagingOrigin;
            var added=Create(args,EntityTypes.Floor,level,null);
            RequireEmpty(added);
            operation="перенос параметров и свойств на ID "+added.Id;
            Transfer(added,data);
            RequireEmpty(added);
            var item=Existing(added);
            var obj=item as IBaseline2DObject;
            Need(obj!=null,"Нельзя записать новый контур перекрытия.");
            operation="запись контура ID "+added.Id;
            Change(()=>obj.SetBaselineInCS(stagingFrame,shape));
            RequireEmpty(added);
            CheckNew(added,shape);
            return added;
        }
        private void CheckNew(Created added,ICurve2D shape)
        {
            operation="проверка перекрытия ID "+added.Id;
            var item=Existing(added);
            var pos=item as ILevelObject;
            Need(pos!=null && pos.LevelId==level && Math.Abs(pos.ElevationAboveLevel-elevation)<0.001,
                "Изменилась отметка новой части.");
            data.Check(item);
            operation="сверка контура ID "+added.Id;
            var actual=outside?((IBaseline2DObject)item).GetBaselineInCS(stagingFrame):Base(item);
            if(S.Plan.Rounds.Count==0)VerifyShape(actual,shape,true);
            else MatchCurve(actual,shape);
            var childIds=staged.Where(c=>c.Host==added.Id && c.Kept!=null).Select(c=>c.Id)
                .Concat(children.Where(c=>c.ReusedBy==added.Id || c.TemporaryHosts.Contains(added.Id)).Select(c=>c.Id));
            var deps=Dependents(item);
            Need(new HashSet<int>(childIds).SetEquals(deps),"Не совпали связи с вырезами. Ожидались ID ["+
                String.Join(", ",childIds)+"], получены ["+String.Join(", ",deps)+"].");
        }
        private void Restore(Child child,Created owner)
        {
            operation="создание на перекрытии ID "+owner.Id;
            var args=model.CreateNewEntityArgs();
            args.TypeId=child.Type;args.HostObjectId=owner.Id;
            if(child.Style>0)args.StyleId=child.Style;
            if(child.Placement.HasValue)args.Placement3D=child.Placement.Value;
            else
            {
                // For a hosted hole Renga may not expose ILevelObject. Place the
                // style on the top face, then compare both actual mesh boundaries.
                Need(child.Type==EntityTypes.Hole,"Renga не передала положение проёма "+child.Id+".");
                var ring=child.Opening.Ring;
                var hint=XYZ;
                hint.Origin=new Point3D{X=(ring.Min(p=>p.X)+ring.Max(p=>p.X))/2,
                    Y=(ring.Min(p=>p.Y)+ring.Max(p=>p.Y))/2,Z=skin.Top};
                args.Placement3D=hint;
            }
            var added=Create(args,child.Type,owner.Id,child);
            operation="свойства выреза ID "+added.Id;
            Transfer(added,child.Data);
            if(child.Type==EntityTypes.Opening)
            {
                operation="запись контура проёма ID "+added.Id;
                var obj=Existing(added) as IBaseline2DObject;
                Need(obj!=null,"Недоступна запись контура отдельного проёма "+child.Id+".");
                var shape=child.Native;
                if(shape==null)shape=child.Opening.Radius>0?
                    factory.CreateCircle2D(Point(child.Opening.Center),child.Opening.Radius):Polygon(child.Opening.Ring);
                Need(shape!=null && shape.IsClosed(),"Не удалось восстановить контур проёма.");
                Change(()=>obj.SetBaselineInCS(XY,shape));
            }
            var copy=Existing(added);
            child.Data.Check(copy);
            Exclusive(copy,owner.Id);
        }
        private void CheckSource()
        {
            operation="проверка исходного перекрытия ID "+id;
            var source=Current();
            Need(!source.Pinned,"Перекрытие закреплено.");
            Check(source,Piece.Whole);
            var actual=Dependents(source);
            Need(new HashSet<int>(actual).SetEquals(children.Select(c=>c.Id)),"Состав зависимых элементов изменился.");
            var objs=model.GetObjects();
            foreach(var c in children)
            {
                var item=objs.GetById(c.Id);
                Need(IsCutout(item) && item.UniqueId==c.Key && item.ObjectType==c.Type && item.Id==c.Id,
                    "Один из исходных вырезов изменился.");
                CheckAffected(c,item);
                if(c.Data!=null)c.Data.Check(item);
            }
        }
        private static void CheckRings(FloorSkin mesh,List<Aperture> expected)
        {
            var candidates=mesh.Rings.ToList();
            foreach(var h in expected)
            {
                int i=candidates.FindIndex(r=>FloorSkin.Match(h,r,mesh.Tol*2));
                Need(i>=0,"Не совпали форма или положение выреза "+h.Id+".");
                candidates.RemoveAt(i);
            }
            Need(candidates.Count==0,"Обнаружены непредусмотренные вырезы.");
        }
        private void CheckCopies(Created left,Created right)
        {
            CheckNew(left,first);CheckNew(right,second);
            foreach(var c in children.Where(x=>x.ReusedBy.HasValue))
            {
                operation="проверка сохранённого проёма ID "+c.Id;
                var existing=model.GetObjects().GetById(c.Id);
                Need(IsCutout(existing) && existing.UniqueId==c.Key,"Изменился сохранённый проём ID "+c.Id+".");
                c.Data.Check(existing);
                if(c.TemporaryHosts.Count==0)Exclusive(existing,c.ReusedBy.Value);
                else CheckAffected(c,existing);
            }
            foreach(var child in staged.Where(c=>c.Kept!=null))
            {
                operation="проверка отдельного выреза ID "+child.Id;
                var item=Existing(child);
                child.Kept.Data.Check(item);Exclusive(item,child.Host);
            }
        }
        // With no hosted cuts remaining the entire cross section was already
        // verified against the committed CAD baseline by CheckNew. Check that the
        // extrusion matches it too. A freshly created solid may not be exported
        // by the 3D scene yet. Do not use that scene as the only source of truth.
        private bool SolidMatches(IModelObject floor,double netArea)
        {
            try {return QuantitiesMatch(floor,netArea);}
            catch(Exception) {return false;} // Optional. Verify the exported solid if unavailable.
        }
        private bool QuantitiesMatch(IModelObject floor,double netArea)
        {
            var q=floor.GetQuantities();
            if(q==null || !q.Contains(Quantities.NetVolume) || !q.Contains(Quantities.NetArea) ||
                !q.Contains(Quantities.NominalThickness))return false;
            var v=q.Get(Quantities.NetVolume);
            if(v==null || !v.HasValue())return false;
            double volume=v.AsVolume(VolumeUnit.VolumeUnit_Millimeters3);
            double area=ReadMeasure(floor,Quantities.NetArea,true);
            double height=ReadMeasure(floor,Quantities.NominalThickness,false);
            if(volume<=0 || area<=0 || height<=0)return false;
            double delta=Math.Max(0.05,netArea*1e-7);
            return Math.Abs(height-(skin.Top-skin.Bottom))<=0.01 &&
                Math.Abs(area-netArea)<=delta && Math.Abs(volume/height-netArea)<=delta;
        }
        private bool SourceMatches()
        {
            // Initial top and bottom faces have already been verified. Re-read
            // every editable opening in project XY after staging the other slabs.
            // Styled holes have no reliable 2D baseline, so always re-export them.
            if(children.Any(c=>c.Type!=EntityTypes.Opening || c.Native==null))return false;
            if(!SolidMatches(Current(),S.Plan.AreaA+S.Plan.AreaB))return false;
            var collection=model.GetObjects();
            foreach(var c in children)
            {
                var obj=collection.GetById(c.Id);
                Need(obj!=null && obj.UniqueId==c.Key,"Изменился исходный проём ID "+c.Id+".");
                var actual=Base(obj);
                if(c.Opening.Radius>0)
                {
                    var arc=actual as IArc2D;
                    if(arc==null || !arc.IsCircular() || !actual.IsClosed())return false;
                    Need(Point(arc.GetCenter()).Near(c.Opening.Center,0.001) &&
                        Math.Abs(arc.GetRadius()-c.Opening.Radius)<0.001,"Изменился круглый проём ID "+c.Id+".");
                }
                else VerifyShape(actual,c.Native,true);
            }
            return true;
        }
        private void CheckSkins(Created left,Created right,bool includeSource)
        {
            var expected=new Dictionary<int,List<Pt>>{{left.Id,WorldOutline(S.Parts.A)},{right.Id,WorldOutline(S.Parts.B)}};
            foreach(var floor in new[]{left,right})
            {
                if(KeptOn(floor).Any())continue;
                operation="проверка площади и объёма ID "+floor.Id;
                var obj=Existing(floor);
                if(SolidMatches(obj,floor==left?S.Plan.AreaA:S.Plan.AreaB))expected.Remove(floor.Id);
            }
            if(includeSource)
            {
                operation="проверка исходных проёмов и объёма ID "+id;
                if(!SourceMatches())expected.Add(id,S.Outline);
            }
            if(expected.Count==0)return;
            operation="чтение граней 3D";
            var meshes=FloorSkin.Read(project,expected);
            if(expected.ContainsKey(id))
            {
                operation="проверка исходных граней ID "+id;
                Need(FloorSkin.Matches(meshes[id].Outer,S.Outline,skin.Tol),"Изменился внешний край перекрытия.");
                Need(Math.Abs(meshes[id].Top-skin.Top)<=0.1 && Math.Abs(meshes[id].Bottom-skin.Bottom)<=0.1,
                    "Изменились отметки исходного перекрытия.");
                CheckRings(meshes[id],S.Voids);
            }
            foreach(var floor in new[]{left,right})
            {
                if(!expected.ContainsKey(floor.Id))continue;
                operation="проверка граней ID "+floor.Id;
                var actual=meshes[floor.Id];
                var kept=KeptOn(floor).ToList();
                CheckRings(actual,kept);
                Need(Math.Abs(actual.Top-skin.Top)<=0.1 && Math.Abs(actual.Bottom-skin.Bottom)<=0.1,
                    "Неверная толщина или отметка новой части.");
                if(S.Plan.Rounds.Count==0)
                    Need(FloorSkin.Matches(actual.Outer,expected[floor.Id],actual.Tol*2),
                        "Не совпал внешний контур новой части.");
                else
                {
                    // The CAD curve is checked separately. Tesselation on the
                    // newly exposed circular faces is controlled by Renga.
                    double net=ReadMeasure(Existing(floor),Quantities.NetArea,true);
                    double area=floor==left?S.Plan.AreaA:S.Plan.AreaB;
                    Need(net>0 && Math.Abs(area-net)<Math.Max(1,area*1e-5),"Не подтверждена площадь части с круглым вырезом.");
                }
            }
        }
        private string ClearStaged()
        {
            if(staged.Count==0)return "Новые объекты не созданы.";
            try
            {
                var current=Current();
                CheckWholeShape(current);
                foreach(var obj in staged)
                {
                    var temp=Existing(obj);
                    if(obj.Kept==null)
                        Need(Dependents(temp).All(n=>staged.Any(x=>x.Id==n && x.Host==obj.Id)),
                            "Новая часть имеет внешние зависимости.");
                    else if(obj.Type==EntityTypes.Opening)
                    {
                        var o=temp as IOpeningParams;
                        Need(o!=null && (o.GetAffectedObjectIds()??new int[0]).All(n=>n==obj.Host),
                            "У копии проёма обнаружены другие связи.");
                    }
                }
                Change(delegate{foreach(var c in staged.AsEnumerable().Reverse())model.DeleteObjectByUniqueId(c.Key);});
                var all=new HashSet<int>(model.GetObjects().GetIds());
                Need(staged.All(c=>!all.Contains(c.Id)) && all.Contains(id),"Не подтверждено удаление копий.");
                return "Временные копии удалены.";
            }
            catch(Exception e){return "Проверьте временные объекты ID "+String.Join(", ",staged.Select(c=>c.Id))+
                ". "+Explain(e)+"\nЕсли после реза других изменений не было, отмените операции резака через Ctrl+Z. Выполнено шагов — "+committed+".";}
        }
        private int[] ExecuteWithVoids()
        {
            bool retired=false;
            string stage="проверка зависимых элементов";
            try
            {
                CheckSource();
                foreach(var c in children.Where(c=>!S.Plan.Crossed.Contains(c.Id)))
                {
                    stage="чтение свойств выреза "+c.Id;
                    operation="параметры отдельного выреза";
                    c.Data=new CopyData(project,model.GetObjects().GetById(c.Id));
                }
                stage="подготовка временных контуров";
                ReserveSpace();
                stage="первая часть с вырезами";
                var a=NewFloor(first);
                stage="вторая часть с вырезами";
                var b=NewFloor(second);
                stage="подготовка к установке частей";
                var install=Installation(a,b);
                if(children.Any(c=>c.Data!=null))
                {
                    // A kept hosted cut needs its final face before creation.
                    // Both baselines are complete before any placement in the model.
                    stage="установка частей для отдельных вырезов";
                    Change(install);
                    outside=false;
                    BindOpenings(a,b);
                }
                foreach(var c in children.Where(c=>c.Data!=null))
                {
                    stage="перенос отдельного выреза "+c.Id;
                    if(!c.ReusedBy.HasValue)Restore(c,S.Plan.Left.Contains(c.Id)?a:b);
                }
                stage="сверка площадей, контуров и зависимостей";
                CheckCopies(a,b);
                CheckSkins(a,b,true);
                CheckSource();
                stage="замена исходного перекрытия";
                Change(delegate{
                    foreach(var c in children.Where(x=>!x.ReusedBy.HasValue))
                    {
                        operation="удаление выреза ID "+c.Id;
                        model.DeleteObjectByUniqueId(c.Key);
                    }
                    operation="удаление перекрытия ID "+id;
                    model.DeleteObjectByUniqueId(key);
                    // In particular, when a single opening was cut there is never
                    // an applied state with both that opening and a new floor here.
                    if(outside)install();
                    operation="применение замены";
                });
                retired=true;
                outside=false;
                foreach(var c in children)c.TemporaryHosts.Clear();
                operation="проверка замены исходных объектов";
                var ids=new HashSet<int>(model.GetObjects().GetIds());
                Need(!ids.Contains(id) && children.All(c=>ids.Contains(c.Id)==c.ReusedBy.HasValue),
                    "Не удалось подтвердить замену перекрытия и сохранение отдельных проёмов.");
                CheckCopies(a,b);
                CheckSkins(a,b,false);
                return new[]{a.Id,b.Id};
            }
            catch(Exception ex)
            {
                string note="Этап — "+stage+".\n"+operation+".\n"+Explain(ex);
                if(retired)throw new InvalidOperationException("Замена применена, но итоговая проверка не пройдена. Сразу отмените замену Ctrl+Z. Число шагов для отмены всей команды — "+committed+".\n"+note);
                string cleanup=ClearStaged();
                throw new Blocked(children.Select(c=>c.Id).ToArray()){Reason=note,
                    Recovery="Замена исходного перекрытия не подтверждена. "+cleanup};
            }
        }
    }
}
