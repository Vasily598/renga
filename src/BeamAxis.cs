using System;
using Renga;

namespace RengaCutter
{
    // All distances are measured in 3D. Only the preview is projected into XY.
    internal sealed class BeamAxis
    {
        private static readonly Placement3D World=new Placement3D{
            xAxis=new Vector3D{X=1},zAxis=new Vector3D{Z=1}};
        private const double Tol=0.001;
        private readonly ICurve3D original;
        private readonly double length;
        private ICurve3D first,second;

        internal BeamAxis(IModelObject item,Sketch s)
        {
            original=Read(item);
            ModelCut.Need(!original.IsClosed(),"Для поперечного реза нужна незамкнутая ось балки.");
            length=original.GetLength();
            ModelCut.Need(length>=2 && length<=1e10,"Длина балки должна быть не меньше 2 мм.");
            s.Kind=Kind.Beam;
            s.Length=length;
            s.Cut=length/2;
            int steps=original.Curve3DType==Curve3DType.Curve3DType_LineSegment?1:256;
            for(int i=0;i<=steps;i++)
            {
                Point3D p=At(original,length*i/steps);
                var xy=new Pt(p.X,p.Y);
                if(i>0)ModelCut.Need((xy-s.Outline[i-1]).Length>Geo.Eps,
                    "Ось балки содержит вертикальный участок. На плане точку реза определить нельзя.");
                s.Outline.Add(xy);
            }
        }
        private static IBaseline3DObject Editable(IModelObject item)
        {
            var axis=item as IBaseline3DObject;
            ModelCut.Need(axis!=null,"Renga не предоставила редактируемую 3D-ось балки.");
            return axis;
        }
        private static ICurve3D Read(IModelObject item)
        {
            var curve=Editable(item).GetBaselineInCS(World);
            ModelCut.Need(curve!=null,"Не удалось прочитать ось балки.");
            return curve;
        }
        private static Point3D At(ICurve3D c,double d)
        {
            if(d<=0)return c.GetBeginPoint();
            if(d>=c.GetLength())return c.GetEndPoint();
            return c.GetPointOn(c.GetParameterAtDistance(c.MinParameter,d,1));
        }
        private static double Distance(Point3D p,Point3D q)
        {
            double x=p.X-q.X,y=p.Y-q.Y,z=p.Z-q.Z;
            return Math.Sqrt(x*x+y*y+z*z);
        }
        private static void Verify(ICurve3D curve,ICurve3D source,double offset,double span)
        {
            ModelCut.Need(curve!=null && !curve.IsClosed() && Math.Abs(curve.GetLength()-span)<Tol,
                "Длина оси балки не совпала с расчётной.");
            double len=curve.GetLength();
            for(int i=0;i<=12;i++)
                ModelCut.Need(Distance(At(curve,len*i/12),At(source,offset+span*i/12))<Tol,
                    "Изменилось положение, направление или высота оси балки.");
        }
        internal void Prepare(double cut)
        {
            ModelCut.Need(cut>=1 && length-cut>=1,"Отступите от обоих концов балки хотя бы на 1 мм.");
            double t=original.GetParameterAtDistance(original.MinParameter,cut,1);
            ModelCut.Need(t>original.MinParameter && t<original.MaxParameter,"Точка реза за пределами оси балки.");
            first=original.GetTrimmed(original.MinParameter,t,1);
            second=original.GetTrimmed(t,original.MaxParameter,1);
            Verify(first,original,0,cut);
            Verify(second,original,cut,length-cut);
            Point3D joint=first.GetEndPoint();
            ModelCut.Need(Distance(joint,second.GetBeginPoint())<Tol,"Оси частей балки не стыкуются.");
            var p=At(first,first.GetLength()-0.01);
            var q=At(second,0.01);
            double a=Distance(p,joint),b=Distance(joint,q);
            double dot=(joint.X-p.X)*(q.X-joint.X)+(joint.Y-p.Y)*(q.Y-joint.Y)+(joint.Z-p.Z)*(q.Z-joint.Z);
            ModelCut.Need(a>Geo.Eps && b>Geo.Eps && dot>0.999999*a*b,
                "В точке излома нет общего перпендикуляра. Перенесите рез внутрь участка балки.");
        }

        internal void CheckOriginal(IModelObject obj){Verify(Read(obj),original,0,length);}
        internal void CheckPart(IModelObject obj,bool left)
        {
            var part=left?first:second;
            Verify(Read(obj),part,0,part.GetLength());
        }
        internal void Set(IModelObject obj,bool left)
        {
            Editable(obj).SetBaselineInCS(World,left?first:second);
        }
    }
}
