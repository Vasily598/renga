using System;
using System.Collections.Generic;
using System.Linq;

namespace RengaCutter
{
    internal sealed class Aperture
    {
        internal int Id;
        internal List<Pt> Ring;
        internal Pt Center;
        internal double Radius;
        internal double Area {get{return Radius>0?Math.PI*Radius*Radius:Math.Abs(Geo.Area(Ring));}}
        internal static Aperture Circle(int id,Pt center,double radius)
        {
            return new Aperture{Id=id,Center=center,Radius=radius,Ring=Sample(center,radius,0,Math.PI*2,96).Take(96).ToList()};
        }
        internal static List<Pt> Sample(Pt center,double r,double a,double sweep,int steps)
        {
            var list=new List<Pt>();
            for(int i=0;i<=steps;i++)
            {
                double t=a+sweep*i/steps;
                list.Add(center+new Pt(r*Math.Cos(t),r*Math.Sin(t)));
            }
            return list;
        }
    }

    internal sealed class VoidPlan
    {
        internal Parts Parts;
        internal readonly List<int> Crossed=new List<int>(),Left=new List<int>(),Right=new List<int>();
        internal readonly List<List<Pt>> Rounds=new List<List<Pt>>();
        internal double AreaA,AreaB;
        private sealed class Pass
        {
            internal double Begin,End;
            internal List<Pt> A,B;
        }
        private sealed class Hit
        {
            internal Pt P;
            internal double T;
        }

        // A circle is intersected analytically. The intermediate vertices are
        // for display and topology only. WithArcs writes a native circular arc.
        private Pass Round(Aperture h,List<Pt> seam,bool ccw)
        {
            var hits=new List<Hit>();
            for(int i=0;i+1<seam.Count;i++)
            {
                Pt d=seam[i+1]-seam[i],w=h.Center-seam[i];
                double t=w.Dot(d)/d.Dot(d),perp=w.Cross(d)/d.Length;
                if(Math.Abs(perp)>h.Radius+Geo.Eps)continue;
                double dt=Math.Sqrt(Math.Max(0,h.Radius*h.Radius-perp*perp))/d.Length;
                foreach(double p in new[]{t-dt,t+dt})
                {
                    if(p*d.Length < -Geo.Eps || (p-1)*d.Length>Geo.Eps)continue;
                    var at=Geo.At(seam[i],seam[i+1],Math.Min(1,Math.Max(0,p)));
                    if(!hits.Any(x=>x.P.Near(at)))hits.Add(new Hit{P=at,T=i+Math.Min(1,Math.Max(0,p))});
                }
            }
            if(hits.Count==0)return null;
            CheckCount(hits.Count,h.Id);
            var start=hits[0];var end=hits[1];
            var sub=Subpath(seam,start.T,end.T,start.P,end.P);
            for(int i=1;i<sub.Count;i++)ModelCut.Need((Geo.At(sub[i-1],sub[i],0.5)-h.Center).Length<h.Radius-Geo.Eps,
                "Линия касается отверстия. Проведите её через отверстие или в стороне.");
            double a=Math.Atan2(start.P.Y-h.Center.Y,start.P.X-h.Center.X);
            double b=Math.Atan2(end.P.Y-h.Center.Y,end.P.X-h.Center.X);
            double sweep=b-a;if(sweep<0)sweep+=2*Math.PI;
            var ab=Arc(h,a,sweep,start.P,end.P);
            var ba=Arc(h,a,sweep-2*Math.PI,start.P,end.P);
            return new Pass{Begin=start.T,End=end.T,A=ccw?ab:ba,B=ccw?ba:ab};
        }
        private List<Pt> Arc(Aperture h,double start,double sweep,Pt a,Pt b)
        {
            int n=Math.Max(4,2*(int)Math.Ceiling(Math.Abs(sweep)*24/Math.PI));
            var arc=Aperture.Sample(h.Center,h.Radius,start,sweep,n);
            arc[0]=a;arc[n]=b;Rounds.Add(arc);return arc;
        }
        private static void CheckCount(int n,int id)
        {
            ModelCut.Need(n==2,"Вырез "+id+". Проведите линию через границу ровно дважды, без касаний.");
        }
        private static Pass Polygon(Aperture h,List<Pt> seam,bool ccw)
        {
            var ring=h.Ring.ToList();
            if((Geo.Area(ring)>0)!=ccw)ring.Reverse();
            var hits=new List<Hit>();
            for(int i=0;i+1<seam.Count;i++)
                for(int j=0;j<ring.Count;j++)
                {
                    double u,v;
                    int k=Geo.Meet(seam[i],seam[i+1],ring[j],ring[(j+1)%ring.Count],out u,out v);
                    if(k==0)continue;
                    ModelCut.Need(k==1,"Линия реза идёт по краю выреза "+h.Id+". Измените траекторию.");
                    Pt p=Geo.At(seam[i],seam[i+1],u);
                    if(!hits.Any(x=>x.P.Near(p)))hits.Add(new Hit{P=p,T=i+u});
                }
            if(hits.Count==0)return null;
            CheckCount(hits.Count,h.Id);
            var parts=Geo.Split(ring,seam);
            var a=parts.A.Take(parts.A.Count-parts.Seam.Count+2).ToList();
            var b=parts.B.Take(parts.B.Count-parts.Seam.Count+2).Reverse().ToList();
            return new Pass{Begin=hits.Min(x=>x.T),End=hits.Max(x=>x.T),A=a,B=b};
        }

        private static List<Pt> Subpath(List<Pt> line,double t0,double t1,Pt a,Pt b)
        {
            var result=new List<Pt>{a};
            for(int i=1;i+1<line.Count;i++)
                if(i>t0 && i<t1 && !line[i].Near(a) && !line[i].Near(b))result.Add(line[i]);
            result.Add(b);return result;
        }
        private static List<Pt> Bypass(List<Pt> seam,List<Pass> cuts,bool first)
        {
            var result=new List<Pt>{seam[0]};
            double t=0;
            foreach(var c in cuts)
            {
                ModelCut.Need(c.Begin>t,"Контуры вырезов касаются или пересекаются.");
                var rim=first?c.A:c.B;
                result.AddRange(Subpath(seam,t,c.Begin,result.Last(),rim[0]).Skip(1));
                result.AddRange(rim.Skip(1));
                t=c.End;
            }
            result.AddRange(Subpath(seam,t,seam.Count-1,result.Last(),seam.Last()).Skip(1));
            return result;
        }
        internal static VoidPlan Build(List<Pt> outline,List<Pt> path,List<Aperture> holes)
        {
            var plain=Geo.Split(outline,path);
            var plan=new VoidPlan();
            var cuts=new List<Pass>();
            bool ccw=Geo.Area(outline)>0;
            double removed=0,keepA=0,keepB=0;
            foreach(var hole in holes)
            {
                var pass=hole.Radius>0?plan.Round(hole,plain.Seam,ccw):Polygon(hole,plain.Seam,ccw);
                if(pass==null)
                {
                    bool onA=Geo.Inside(plain.A,hole.Ring[0]);
                    ModelCut.Need(onA!=Geo.Inside(plain.B,hole.Ring[0]),"Не определена сторона выреза "+hole.Id+".");
                    if(onA){plan.Left.Add(hole.Id);keepA+=hole.Area;}
                    else {plan.Right.Add(hole.Id);keepB+=hole.Area;}
                    continue;
                }
                plan.Crossed.Add(hole.Id);cuts.Add(pass);
                removed+=Math.Abs(Geo.Area(pass.A.Concat(pass.B.AsEnumerable().Reverse()).ToList()));
            }
            cuts.Sort((a,b)=>a.Begin.CompareTo(b.Begin));
            var first=cuts.Count==0?plain.A:Geo.Split(outline,Bypass(plain.Seam,cuts,true)).A;
            var second=cuts.Count==0?plain.B:Geo.Split(outline,Bypass(plain.Seam,cuts,false)).B;
            double sum=Math.Abs(Geo.Area(first))+Math.Abs(Geo.Area(second))+removed;
            ModelCut.Need(Math.Abs(sum-Math.Abs(Geo.Area(outline)))<Math.Max(0.01,sum*1e-9),
                "Площадь частей не совпала с площадью перекрытия с вырезами.");
            plan.Parts=new Parts{A=first,B=second,Seam=plain.Seam};
            plan.AreaA=plan.TrueArea(first)-keepA;
            plan.AreaB=plan.TrueArea(second)-keepB;
            double sourceArea=Math.Abs(Geo.Area(outline))-holes.Sum(h=>h.Area);
            ModelCut.Need(plan.AreaA>0 && plan.AreaB>0 && Math.Abs(plan.AreaA+plan.AreaB-sourceArea)<Math.Max(0.02,sum*1e-9),
                "Не совпала чистая площадь перекрытия.");
            return plan;
        }
        private double TrueArea(List<Pt> points)
        {
            double area=Geo.Area(points);
            foreach(var arc in Rounds)
            {
                int i=points.FindIndex(p=>p.Near(arc[0]));
                if(i<0)continue;
                int sign=points[(i+1)%points.Count].Near(arc[1])?1:
                    points[(i+points.Count-1)%points.Count].Near(arc[1])?-1:0;
                if(sign==0)continue;
                var u=arc[1]-arc[0];var v=arc[2]-arc[1];
                double angle=Math.Atan2(u.Cross(v),u.Dot(v));
                double radius=u.Length/(2*Math.Sin(angle/2));
                double correction=(angle-Math.Sin(angle))*radius*radius/2;
                area+=sign*(arc.Count-1)*correction;
            }
            return Math.Abs(area);
        }
        internal string Confirmation()
        {
            return "Будут созданы два новых перекрытия взамен исходного. Идентификаторы изменятся.\n\n"+
                (Crossed.Count>0?"Вырезов на линии реза — "+Crossed.Count+". Их форма войдёт в контуры частей. Отдельные объекты, их марки и свойства будут удалены.\n\n":"")+
                (Left.Count+Right.Count>0?"Остальные отверстия и проёмы сохранятся отдельно. Если понадобится создать их заново, изменятся их ID.\n\n":"")+
                "Проверьте привязки размеров и марок после замены. Продолжить?";
        }
    }
}
