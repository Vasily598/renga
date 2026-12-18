using System;
using System.Collections.Generic;
using System.Linq;

namespace RengaCutter
{
    internal struct Pt
    {
        internal double X, Y;
        public Pt(double x, double y) { X=x; Y=y; }
        public static Pt operator +(Pt a, Pt b) { return new Pt(a.X+b.X,a.Y+b.Y); }
        public static Pt operator -(Pt a, Pt b) { return new Pt(a.X-b.X,a.Y-b.Y); }
        public static Pt operator *(Pt a,double k) { return new Pt(a.X*k,a.Y*k); }
        internal double Length { get { return Math.Sqrt(X*X+Y*Y); } }
        internal double Dot(Pt b) { return X*b.X+Y*b.Y; }
        internal double Cross(Pt b) { return X*b.Y-Y*b.X; }
        internal bool Near(Pt p,double tol=Geo.Eps) { return (this-p).Length<=tol; }
    }

    internal sealed class Parts
    {
        internal List<Pt> A, B, Seam;
    }

    internal static class Geo
    {
        internal const double Eps=0.00001; // millimetres
        private static void Require(bool b,string s) { if (!b) throw new InvalidOperationException(s); }
        private static double Clamp(double t) { return Math.Min(1,Math.Max(0,t)); }
        internal static double Fraction(Pt p,Pt a,Pt b)
        {
            Pt d=b-a;
            return d.Length<=Eps ? 0 : Clamp((p-a).Dot(d)/d.Dot(d));
        }
        internal static Pt At(Pt a,Pt b,double t) { return a+(b-a)*t; }

        internal static double Area(IList<Pt> points)
        {
            double result=0;
            for(int i=1;i+1<points.Count;i++)
                result+=(points[i]-points[0]).Cross(points[i+1]-points[0]);
            return result/2;
        }

        // 0 disjoint, 1 single contact, 2 common interval.
        internal static int Meet(Pt a,Pt b,Pt c,Pt d,out double u,out double v)
        {
            Pt r=b-a, s=d-c, w=c-a;
            double den=r.Cross(s), lr=r.Length, ls=s.Length;
            u=v=0;
            if(Math.Abs(den)<=1e-12*lr*ls)
            {
                if(Math.Abs(w.Cross(r))>Eps*lr) return 0;
                double t=w.Dot(r)/r.Dot(r), h=(d-a).Dot(r)/r.Dot(r);
                double lo=Math.Max(0,Math.Min(t,h)), hi=Math.Min(1,Math.Max(t,h));
                if((lo-hi)*lr>Eps) return 0;
                if((hi-lo)*lr>Eps) return 2;
                u=Clamp((lo+hi)/2);
                v=Fraction(At(a,b,u),c,d);
                return 1;
            }
            u=w.Cross(s)/den; v=w.Cross(r)/den;
            if(u*lr < -Eps || (u-1)*lr>Eps || v*ls < -Eps || (v-1)*ls>Eps) return 0;
            u=Clamp(u); v=Clamp(v);
            return 1;
        }

        private static void Simple(IList<Pt> p,bool loop)
        {
            int n=p.Count, segments=loop?n:n-1;
            Require(n >= (loop?3:2),"Укажите минимум две точки линии реза.");
            for(int i=0;i<segments;i++)
            {
                double length=(p[i]-p[(i+1)%n]).Length;
                Require(length>=0.001 && !double.IsInfinity(length),"Недопустимая или повторная точка контура.");
            }
            for(int i=0;i<segments;i++)
                for(int j=i+1;j<segments;j++)
                {
                    double u,v;
                    int k=Meet(p[i],p[(i+1)%n],p[j],p[(j+1)%n],out u,out v);
                    if(k==0 || (k==1 && (j==i+1 || (loop && i==0 && j==segments-1)))) continue;
                    throw new InvalidOperationException(loop ? "Контур пересекает сам себя." : "Линия пересекает себя или возвращается по тому же отрезку.");
                }
            if(loop) Require(Math.Abs(Area(p))>0.01,"Слишком малая площадь части.");
        }

        internal static void ValidateFloor(IList<Pt> p) { Simple(p,true); }
        internal static bool Inside(IList<Pt> border,Pt p)
        {
            bool inside=false;
            for(int i=0;i<border.Count;i++)
            {
                var a=border[i]; var b=border[(i+1)%border.Count];
                if((a.Y>p.Y)!=(b.Y>p.Y) && p.X-a.X < (b.X-a.X)*(p.Y-a.Y)/(b.Y-a.Y))
                    inside=!inside;
            }
            return inside;
        }
        private sealed class Hit
        {
            public Pt Point;
            public double Along, Rim;
        }

        internal static Parts Split(IList<Pt> border,IList<Pt> path)
        {
            ValidateFloor(border);
            Simple(path,false);
            var hits=new List<Hit>();
            for(int i=0;i<path.Count-1;i++)
                for(int j=0;j<border.Count;j++)
                {
                    double u,v;
                    var c=border[j]; var d=border[(j+1)%border.Count];
                    int k=Meet(path[i],path[i+1],c,d,out u,out v);
                    if(k==0) continue;
                    Require(k!=2,"Линия реза не должна идти вдоль края перекрытия.");
                    var q=At(c,d,v);
                    if(q.Near(c)) {q=c; v=0;} else if(q.Near(d)) {q=d; v=1;}
                    if(hits.Any(t=>t.Point.Near(q))) continue;
                    hits.Add(new Hit {Point=q, Along=i+u, Rim=(j+v)%border.Count});
                }
            Require(hits.Count==2,hits.Count<2 ? "Доведите линию до другого края или за контур." :
                "Линия касается границы более двух раз. Измените траекторию.");
            hits.Sort((x,y)=>x.Along.CompareTo(y.Along));
            var first=hits[0]; var last=hits[1];
            Require((path[0].Near(first.Point)||!Inside(border,path[0])) &&
                (path[path.Count-1].Near(last.Point)||!Inside(border,path[path.Count-1])),
                "Начните и закончите рез на границе или снаружи.");
            var cut=new List<Pt>{first.Point};
            for(int i=1;i<path.Count-1;i++)
                if(i>first.Along && i<last.Along && !path[i].Near(first.Point) && !path[i].Near(last.Point)) cut.Add(path[i]);
            cut.Add(last.Point);
            for(int i=0;i+1<cut.Count;i++)
                Require(Inside(border,At(cut[i],cut[i+1],0.5)),"Внутренняя часть реза должна находиться в перекрытии.");
            var a=Part(border,first,last,cut,true);
            var b=Part(border,last,first,cut,false);
            double original=Area(border);
            Require(Area(a)*original>0 && Area(b)*original>0 &&
                Math.Abs(Area(a)+Area(b)-original)<=Math.Max(0.001,Math.Abs(original)*1e-10),
                "Площади двух частей не совпадают с исходной. Рез отменён.");
            return new Parts { A=a, B=b, Seam=cut };
        }

        private static List<Pt> Part(IList<Pt> border,Hit start,Hit end,List<Pt> cut,bool reverse)
        {
            var result=new List<Pt>{start.Point};
            double finish=end.Rim+(end.Rim<=start.Rim?border.Count:0);
            for(int j=(int)Math.Floor(start.Rim)+1;j<finish;j++) result.Add(border[j%border.Count]);
            result.Add(end.Point);
            for(int i=1;i<cut.Count-1;i++) result.Add(cut[reverse?cut.Count-1-i:i]);
            Simple(result,true);
            return result;
        }

        // A guide may be a chain of independently drawn lines, selected in any order.
        internal static List<Pt> Join(List<Pt[]> lines)
        {
            if(lines.Count==0) return new List<Pt>();
            var rest=new List<Pt[]>(lines);
            var result=rest[0].ToList();
            rest.RemoveAt(0);
            while(rest.Count>0)
            {
                int i=rest.FindIndex(s=>s.Any(p=>p.Near(result[0])||p.Near(result.Last())));
                Require(i>=0,"Линии должны образовывать непрерывную цепочку без развилок.");
                var seg=rest[i]; rest.RemoveAt(i);
                if(seg[0].Near(result.Last())) result.Add(seg[1]);
                else if(seg[1].Near(result.Last())) result.Add(seg[0]);
                else result.Insert(0,seg[0].Near(result[0])?seg[1]:seg[0]);
            }
            Simple(result,false);
            return result;
        }
    }
}
