using System;
using System.Collections.Generic;
using System.Linq;
using Renga;
using P = Renga.Parameters;

namespace RengaCutter
{
    internal enum Piece { Whole, First, Second }
    internal sealed class CopyData
    {
        private sealed class Entry
        {
            internal Guid Id;
            internal string Name;
            internal object Value;
            internal bool Formula;
            internal PropertyType Kind;
        }
        private readonly List<Entry> parameters=new List<Entry>();
        private readonly List<Entry> properties=new List<Entry>();
        private readonly int[] layers;
        private readonly int? material;
        private readonly int? beamMaterial;
        private readonly bool checkBeamMaterial;
        private readonly Guid kind;
        internal int Count { get {return properties.Count;} }
        internal int LayerCount { get {return layers==null ? 0 : layers.Length;} }

        // Identifiers, computed parent data and quantities belong to each resulting object.
        private static readonly Guid[] Omit={P.UniqueId,P.ObjectType,P.ParentObjectName,P.ParentObjectUniqueId,
            P.ParentObjectType,P.ParentObjectMark,P.ParentObjectVerticalOffset,P.Count,P.Pinned};
        private static int Priority(Guid id)
        {
            if(id==P.LevelId) return 0;
            if(id==P.LayeredMaterialId || id==P.BeamStyleId || id==P.HoleStyleId) return 1;
            if(id==P.HoleExtent || id==P.HolePositionRelativeToAxis || id==P.OpeningReinforcementStyleId)return 2;
            if(id==P.WallPositionRelativeToBaseline || id==P.BeamPositionRelativeToAxis || id==P.MaterialId) return 2;
            if(id==P.WallReinforcementStyleId || id==P.FloorReinforcementStyleId || id==P.BeamReinforcementStyleId) return 3;
            if(id==P.Mark || id==P.ObjectName) return 5;
            return 4;
        }
        private static IEnumerable<Guid> Keys(IGuidCollection ids)
        {
            if(ids==null) throw new InvalidOperationException("Renga не вернула перечень свойств.");
            int n=ids.Count;
            for(int i=0;i<n;i++)yield return ids.Get(i);
        }
        internal CopyData(IProject project,IModelObject source)
        {
            kind=source.ObjectType;
            var pars=source.GetParameters();
            var props=source.GetProperties();
            if(pars==null || props==null)throw new InvalidOperationException("Параметры или свойства исходного объекта недоступны.");
            foreach(var key in Keys(pars.GetIds()).Except(Omit).OrderBy(Priority))
            {
                var p=pars.Get(key);
                parameters.Add(new Entry { Id=key, Name=p.Definition.Text ?? p.Definition.Name, Value=Read(p) });
            }
            if(kind==EntityTypes.Beam)
            {
                var mat=source as IObjectWithMaterial;
                checkBeamMaterial=mat!=null;
                if(checkBeamMaterial && mat.HasMaterial())beamMaterial=mat.MaterialId;
                ModelCut.Need(parameters.Any(e=>e.Id==P.BeamStyleId && e.Value is int),
                    "Не удалось прочитать стиль сечения балки.");
                ModelCut.Need(parameters.Any(e=>e.Id==P.BeamStart && e.Value is int) &&
                    parameters.Any(e=>e.Id==P.BeamEnd && e.Value is int),
                    "Renga не предоставила параметры торцов балки.");
            }
            foreach(var key in Keys(props.GetIds()))
            {
                var p=props.Get(key);
                bool formula=!String.IsNullOrWhiteSpace(project.PropertyManager.GetExpression(key,kind));
                properties.Add(new Entry {Id=key,Name=p.Name, Kind=p.Type, Formula=formula,Value=formula?null:Read(p)});
            }
            var layered=source as IObjectWithLayeredMaterial;
            if(layered!=null && layered.HasLayeredMaterial())
            {
                material=layered.LayeredMaterialId;
                layers=LayerIds(layered);
            }
        }

        internal void SetCreationStyle(INewEntityArgs args)
        {
            if(kind!=EntityTypes.Beam)return;
            int style=(int)parameters.First(e=>e.Id==P.BeamStyleId).Value;
            if(style>0)args.StyleId=style;
        }

        // Renga BeamStart and BeamEnd use 1 for a perpendicular cut.
        // Keep the two exterior ends. Only the two faces at the joint are new.
        private object Expected(Entry e,Piece part)
        {
            if(kind==EntityTypes.Beam && ((part==Piece.First && e.Id==P.BeamEnd) ||
                (part==Piece.Second && e.Id==P.BeamStart)))return 1;
            return e.Value;
        }
        internal Action FirstEnd(IModelObject source)
        {
            var end=parameters.First(e=>e.Id==P.BeamEnd);
            if(Same(end.Value,1))return delegate{};
            var parameter=Parameter(source.GetParameters(),end);
            ModelCut.Need(!parameter.IsReadOnly,"Renga закрыла изменение торца балки. Разделение отменено.");
            return ()=>FieldAction(end,"Установка поперечного торца",()=>parameter.SetIntValue(1));
        }

        private static int[] LayerIds(IObjectWithLayeredMaterial obj)
        {
            var list=obj.GetLayers();
            return Enumerable.Range(0,list.Count).Select(i=>list.Get(i).MaterialId).ToArray();
        }

        internal static bool Same(object a,object b)
        {
            if(a is double && b is double)
                return Math.Abs((double)a-(double)b)<=Math.Max(1e-7,Math.Abs((double)a)*1e-11);
            return Object.Equals(a,b);
        }

        private static object Read(IParameter p)
        {
            if(!p.HasValue) return null;
            switch(p.ValueType)
            {
                case ParameterValueType.ParameterValueType_String:return p.GetStringValue();
                case ParameterValueType.ParameterValueType_Bool:return p.GetBoolValue();
                case ParameterValueType.ParameterValueType_Double:return p.GetDoubleValue();
                case ParameterValueType.ParameterValueType_Int:return p.GetIntValue();
                default:throw new InvalidOperationException("Неизвестный тип параметра " + p.Definition.Text);
            }
        }

        private static void Write(IParameter p,object value)
        {
            if(value is int) p.SetIntValue((int)value);
            else if(value is double) p.SetDoubleValue((double)value);
            else if(value is bool) p.SetBoolValue((bool)value);
            else p.SetStringValue((string)value);
        }

        private static void FieldAction(Entry e,string step,Action run)
        {
            try { run(); }
            catch(Exception ex)
            {
                string name=String.IsNullOrWhiteSpace(e.Name)?e.Id.ToString():e.Name;
                throw new InvalidOperationException(step+" «"+name+"».\n"+ex.Message,ex);
            }
        }

        private static IParameter Parameter(IParameterContainer fields,Entry e)
        {
            var p=fields.Get(e.Id);
            if(p==null)throw new InvalidOperationException("Renga не вернула параметр.");
            return p;
        }

        // Build a write list outside any operation, on the re-opened, committed object.
        // Style choices can change thickness and the availability of other fields.
        internal List<Action> Plan(IModelObject target,bool styles,bool profileOnly=false)
        {
            var work=new List<Action>();
            var fields=target.GetParameters();
            if(fields==null)throw new InvalidOperationException("Renga не вернула параметры второй части.");
            foreach(var entry in parameters)
            {
                var e=entry;
                if(e.Id==P.LevelId || (Priority(e.Id)<=3)!=styles)continue;
                if(kind==EntityTypes.Beam && styles && (e.Id==P.BeamStyleId)!=profileOnly)continue;
                FieldAction(e,"Сравнение параметра",delegate {
                    var p=Parameter(fields,e);
                    object value=Expected(e,Piece.Second);
                    if(Same(Read(p),value))return;
                    // Read-only derived fields are verified again after the editable fields.
                    if(p.IsReadOnly)return;
                    if(value==null)
                        throw new InvalidOperationException("Новое значение нельзя очистить через API.");
                    work.Add(()=>FieldAction(e,"Запись параметра",()=>Write(p,value)));
                });
            }
            if(styles)return work;
            foreach(var entry in properties)
            {
                var e=entry;
                if(e.Formula)continue;
                FieldAction(e,"Сравнение свойства",delegate {
                    var p=GetProperty(target,e);
                    if(Same(Read(p),e.Value))return;
                    work.Add(()=>FieldAction(e,"Запись свойства",()=>Write(p,e.Value)));
                });
            }
            return work;
        }

        private static IProperty GetProperty(IModelObject obj,Entry e)
        {
            var properties=obj.GetProperties();
            var p=properties==null?null:properties.Get(e.Id);
            if(p==null) throw new InvalidOperationException("Нет свойства «"+e.Name+"».");
            if(p.Type!=e.Kind) throw new InvalidOperationException("Изменился тип свойства «"+e.Name+"».");
            return p;
        }

        internal void Check(IModelObject obj,Piece part=Piece.Whole)
        {
            if(obj.ObjectType!=kind) throw new InvalidOperationException("Изменился тип объекта.");
            var pars=obj.GetParameters();
            foreach(var e in parameters)
            {
                FieldAction(e,"Проверка параметра",delegate {
                    if(!Same(Read(Parameter(pars,e)),Expected(e,part)))
                        throw new InvalidOperationException("Значение не совпадает с исходным.");
                });
            }
            foreach(var e in properties)
            {
                FieldAction(e,"Проверка свойства",delegate {
                    var p=GetProperty(obj,e);
                    if(!e.Formula && !Same(Read(p),e.Value))
                        throw new InvalidOperationException("Значение не совпадает с исходным.");
                });
            }
            if(checkBeamMaterial)
            {
                var mat=obj as IObjectWithMaterial;
                if(mat==null || mat.HasMaterial()!=beamMaterial.HasValue ||
                    (beamMaterial.HasValue && mat.MaterialId!=beamMaterial.Value))
                    throw new InvalidOperationException("Материал балки не совпадает с исходным.");
            }
            var layered=obj as IObjectWithLayeredMaterial;
            if(material.HasValue)
            {
                if(layered==null || !layered.HasLayeredMaterial() || layered.LayeredMaterialId!=material.Value ||
                    !layers.SequenceEqual(LayerIds(layered)))
                    throw new InvalidOperationException("Изменился многослойный материал или порядок слоёв.");
            }
            else if(layered!=null && layered.HasLayeredMaterial())
                throw new InvalidOperationException("Вторая часть получила другой материал.");
        }

        private static object Read(IProperty p)
        {
            if(!p.HasValue()) return null;
            switch(p.Type)
            {
                case PropertyType.PropertyType_Double:return p.GetDoubleValue();
                case PropertyType.PropertyType_String:return p.GetStringValue();
                case PropertyType.PropertyType_Angle:return p.GetAngleValue(AngleUnit.AngleUnit_Radians);
                case PropertyType.PropertyType_Area:return p.GetAreaValue(AreaUnit.AreaUnit_Meters2);
                case PropertyType.PropertyType_Boolean:return p.GetBooleanValue();
                case PropertyType.PropertyType_Enumeration:return p.GetEnumerationValue();
                case PropertyType.PropertyType_Integer:return p.GetIntegerValue();
                case PropertyType.PropertyType_Length:return p.GetLengthValue(LengthUnit.LengthUnit_Millimeters);
                case PropertyType.PropertyType_Logical:return p.GetLogicalValue();
                case PropertyType.PropertyType_Mass:return p.GetMassValue(MassUnit.MassUnit_Kilograms);
                case PropertyType.PropertyType_Volume:return p.GetVolumeValue(VolumeUnit.VolumeUnit_Meters3);
                default:throw new InvalidOperationException("Неизвестный тип свойства «"+p.Name+"».");
            }
        }
        private static void Write(IProperty p,object v)
        {
            if(v==null){p.ResetValue();return;}
            switch(p.Type)
            {
                case PropertyType.PropertyType_Double:p.SetDoubleValue((double)v);break;
                case PropertyType.PropertyType_String:p.SetStringValue((string)v);break;
                case PropertyType.PropertyType_Angle:p.SetAngleValue((double)v,AngleUnit.AngleUnit_Radians);break;
                case PropertyType.PropertyType_Area:p.SetAreaValue((double)v,AreaUnit.AreaUnit_Meters2);break;
                case PropertyType.PropertyType_Boolean:p.SetBooleanValue((bool)v);break;
                case PropertyType.PropertyType_Enumeration:p.SetEnumerationValue((string)v);break;
                case PropertyType.PropertyType_Integer:p.SetIntegerValue((int)v);break;
                case PropertyType.PropertyType_Length:p.SetLengthValue((double)v,LengthUnit.LengthUnit_Millimeters);break;
                case PropertyType.PropertyType_Logical:p.SetLogicalValue((Logical)v);break;
                case PropertyType.PropertyType_Mass:p.SetMassValue((double)v,MassUnit.MassUnit_Kilograms);break;
                case PropertyType.PropertyType_Volume:p.SetVolumeValue((double)v,VolumeUnit.VolumeUnit_Meters3);break;
                default:throw new InvalidOperationException("Неизвестный тип свойства.");
            }
        }
    }
}
