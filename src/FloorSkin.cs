using System;
using System.Linq;
using System.Collections.Generic;
using Renga;

namespace RengaCutter
{
    // Trace the actual top and bottom boundaries, including styled Hole objects
    // for which the 9.4 API does not expose a separate baseline.
    internal sealed class FloorSkin
    {
        internal List<List<Pt>> Rings;
        internal List<Pt> Outer;
        internal double Top,Bottom,Tol;
        private struct Face
        {
            internal Pt A,B,C;
            internal double Z;
        }
        private static void Add(Dictionary<Pt,HashSet<Pt>> edges,Pt a,Pt b)
        {
            if(!edges.ContainsKey(a))edges[a]=new HashSet<Pt>();
            if(!edges[a].Add(b))edges[a].Remove(b);
        }
        private static void Edge(Dictionary<Pt,HashSet<Pt>> edges,Pt a,Pt b)
        {
            if(a.Near(b,1e-10))return;
            Add(edges,a,b);Add(edges,b,a);
        }
        private static List<List<Pt>> Loops(List<Face> faces,double z,double factor,double tol)
        {
            var edges=new Dictionary<Pt,HashSet<Pt>>();
            foreach(var f in faces.Where(x=>x.Z==z))
            {
                Edge(edges,f.A,f.B);Edge(edges,f.B,f.C);Edge(edges,f.C,f.A);
            }
            var seen=new HashSet<Pt>();
            var loops=new List<List<Pt>>();
            foreach(var root in edges.Keys)
            {
                if(seen.Contains(root)||edges[root].Count==0)continue;
                var loop=new List<Pt>();
                Pt cur=root,prev=root;
                do
                {
                    ModelCut.Need(seen.Add(cur) && edges[cur].Count==2,"Не удалось однозначно собрать границы отверстий.");
                    loop.Add(cur*factor);
                    var next=edges[cur].First(n=>!n.Equals(prev));prev=cur;cur=next;
                }while(!cur.Equals(root));
                Simplify(loop,tol/4);
                Geo.ValidateFloor(loop);
                loops.Add(loop);
            }
            return loops.OrderByDescending(x=>Math.Abs(Geo.Area(x))).ToList();
        }
        internal static void Simplify(List<Pt> p,double tolerance)
        {
            for(int i=p.Count-1;i>=0 && p.Count>3;i--)
            {
                var a=p[(i+p.Count-1)%p.Count];var b=p[(i+1)%p.Count];
                if(Geo.At(a,b,Geo.Fraction(p[i],a,b)).Near(p[i],tolerance))p.RemoveAt(i);
            }
        }
        internal static double EdgeDistance(List<Pt> p,Pt q)
        {
            double best=double.MaxValue;
            for(int i=0;i<p.Count;i++)
            {
                Pt a=p[i],b=p[(i+1)%p.Count];
                best=Math.Min(best,(Geo.At(a,b,Geo.Fraction(q,a,b))-q).Length);
            }
            return best;
        }
        internal static bool Matches(List<Pt> a,List<Pt> b,double tol)
        {
            return a.All(p=>EdgeDistance(b,p)<=tol) && b.All(p=>EdgeDistance(a,p)<=tol)
                && Math.Abs(Math.Abs(Geo.Area(a))-Math.Abs(Geo.Area(b)))<=tol*(Perimeter(a)+Perimeter(b));
        }
        internal static double Perimeter(List<Pt> p)
        {
            double total=0;
            for(int i=0;i<p.Count;i++)total+=(p[i]-p[(i+1)%p.Count]).Length;
            return total;
        }
        internal static Dictionary<int,FloorSkin> Read(IProject project,Dictionary<int,List<Pt>> outlines)
        {
            var results=new Dictionary<int,FloorSkin>();
            var scene=project.DataExporter.GetObjects3D();
            int n=scene.Count;
            for(int i=0;i<n && results.Count<outlines.Count;i++)
            {
                var obj=scene.Get(i);
                int id=obj.ModelObjectId;
                if(!outlines.ContainsKey(id)||obj.ModelObjectType!=EntityTypes.Floor)continue;
                try {results[id]=FromObject(obj,outlines[id]);}
                catch(Exception ex){throw new InvalidOperationException("Перекрытие ID "+id+". "+ex.Message,ex);}
            }
            ModelCut.Need(results.Count==outlines.Count,"Renga не передала 3D-геометрию перекрытий ID "+
                String.Join(", ",outlines.Keys.Except(results.Keys))+".");
            return results;
        }

        internal static FloorSkin FromObject(IExportedObject3D obj,List<Pt> outline)
        {
            var faces=new List<Face>();
            double top=double.MinValue,bottom=double.MaxValue;
            int meshes=obj.MeshCount;
            for(int m=0;m<meshes;m++)
            {
                var mesh=obj.GetMesh(m);
                int grids=mesh.GridCount;
                for(int g=0;g<grids;g++)
                {
                    var grid=mesh.GetGrid(g);
                    int count=grid.VertexCount;
                    var verts=new FloatPoint3D[count];
                    for(int v=0;v<count;v++)
                    {
                        var point=grid.GetVertex(v);
                        verts[v]=point;
                        top=Math.Max(top,point.Z);bottom=Math.Min(bottom,point.Z);
                    }
                    int tris=grid.TriangleCount;
                    for(int k=0;k<tris;k++)
                    {
                        var face=grid.GetTriangle(k);
                        var a=verts[face.V0];var b=verts[face.V1];var c=verts[face.V2];
                        if(a.Z!=b.Z || a.Z!=c.Z)continue;
                        var f=new Face{A=new Pt(a.X,a.Y),B=new Pt(b.X,b.Y),C=new Pt(c.X,c.Y),Z=a.Z};
                        if(Math.Abs((f.B-f.A).Cross(f.C-f.A))>1e-12)faces.Add(f);
                    }
                }
            }
            ModelCut.Need(top>bottom && faces.Any(f=>f.Z==top) && faces.Any(f=>f.Z==bottom),
                "Для реза с отверстиями нужно горизонтальное перекрытие с верхней и нижней гранями.");
            double span=outline.Max(v=>v.X)-outline.Min(v=>v.X);
            var pts=faces.Where(f=>f.Z==top).SelectMany(f=>new[]{f.A,f.B,f.C}).ToArray();
            double w=pts.Max(v=>v.X)-pts.Min(v=>v.X);
            double scale=Math.Abs(w*1000-span)<Math.Abs(w-span)?1000:1;
            double tol=Math.Max(0.01,outline.Max(v=>Math.Max(Math.Abs(v.X),Math.Abs(v.Y)))*1.4e-7);
            ModelCut.Need(tol<=0.5 && Math.Abs(w*scale-span)<tol*2,"Не совпали габариты перекрытия или недостаточна точность сетки.");
            var high=Loops(faces,top,scale,tol);
            var low=Loops(faces,bottom,scale,tol);
            ModelCut.Need(high.Count>0 && high.Count==low.Count && high.All(p=>low.Count(q=>Matches(p,q,tol))==1),
                "Контуры верхней и нижней граней различаются. Вырезов сверху — "+Math.Max(0,high.Count-1)+
                ", снизу — "+Math.Max(0,low.Count-1)+". Толщина по 3D — "+((top-bottom)*scale).ToString("0.###")+
                " мм. Нужен вертикальный сквозной вырез одинаковой формы.");
            return new FloorSkin{Outer=high[0],Rings=high.Skip(1).ToList(),Top=top*scale,Bottom=bottom*scale,Tol=tol};
        }
        internal static bool Match(Aperture hole,List<Pt> ring,double tol)
        {
            return hole.Radius>0 ? ring.Count>=8 && Geo.Inside(ring,hole.Center) &&
                ring.All(p=>Math.Abs((p-hole.Center).Length-hole.Radius)<=tol)
                : Matches(hole.Ring,ring,tol);
        }
        internal static Aperture Describe(int id,List<Pt> ring,double tol,double area,double perimeter)
        {
            ModelCut.Need(area>0,"Renga не предоставила площадь отверстия "+id+".");
            double poly=Math.Abs(Geo.Area(ring)),length=Perimeter(ring);
            double radius=Math.Sqrt(area/Math.PI);
            if(ring.Count>=8 && Math.Abs(area-poly)>area*1e-6 && (perimeter<=0 ||
                Math.Abs(perimeter-2*Math.PI*radius)<Math.Max(0.02,perimeter*1e-5)))
            {
                var a=ring[0];var b=ring.OrderByDescending(p=>(p-a).Length).First();
                var c=ring.OrderByDescending(p=>Math.Abs((b-a).Cross(p-a))).First();
                var u=b-a;var v=c-a;
                double k=2*u.Cross(v);
                if(Math.Abs(k)>Geo.Eps)
                {
                    var center=a+new Pt(v.Y*u.Dot(u)-u.Y*v.Dot(v),u.X*v.Dot(v)-v.X*u.Dot(u))*(1/k);
                    var circle=Aperture.Circle(id,center,radius);
                    if(Match(circle,ring,2*tol))return circle;
                }
            }
            ModelCut.Need(Math.Abs(area-poly)<=Math.Max(0.01,length*tol) &&
                (perimeter<=0 || Math.Abs(perimeter-length)<Math.Max(0.01,ring.Count*tol*2)),
                "Вырез "+id+". Площадь или периметр не совпадают. Сложный криволинейный профиль не будет заменён ломаной.");
            return new Aperture{Id=id,Ring=ring.ToList()};
        }
    }
}
