using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;

namespace RengaCutter
{
    internal sealed partial class Plot
    {
        private static readonly Color LeftInk=Color.FromArgb(0,102,109);
        private static readonly Color RightInk=Color.FromArgb(44,79,154);
        private static readonly Color Witness=Color.FromArgb(107,134,154);
        private float Unit {get{return Math.Max(1f,Font.Height/17f);}}

        private void FitDimensions()
        {
            double u=Unit;
            double x=maxX-minX,y=maxY-minY;
            bool curved=s.Outline.Count>2;
            double side=curved?66:73+24*y/Math.Max(Geo.Eps,x+y);
            scale=Math.Min(Math.Max(1,Width-side*2*u)/Math.Max(0.01,x),
                Math.Max(1,Height-(curved?206:172)*u)/Math.Max(0.01,y));
            dy-=(curved?36:13)*u;
        }

        private static string Millimetres(double value)
        {
            return value.ToString("0.###",CultureInfo.GetCultureInfo("ru-RU"))+" мм";
        }
        private static void Arrow(Graphics g,Brush brush,float x,float y,int dir,float u)
        {
            float wing=3.25f*u;
            g.FillPolygon(brush,new[]{new PointF(x,y),new PointF(x+dir*10*u,y-wing),
                new PointF(x+dir*10*u,y+wing)});
        }
        private static void Span(Graphics g,float x,float end,float y,float u,Color color)
        {
            using(var line=new Pen(color,1.35f*u))
            using(var brush=new SolidBrush(color))
            {
                g.DrawLine(line,x,y,end,y);
                if(end-x>=26*u)
                {
                    Arrow(g,brush,x,y,1,u);
                    Arrow(g,brush,end,y,-1,u);
                }
                else
                {
                    // Put the heads outside a very short interval.
                    g.DrawLine(line,x-17*u,y,end+17*u,y);
                    Arrow(g,brush,x,y,-1,u);
                    Arrow(g,brush,end,y,1,u);
                }
            }
        }
        private static void Caption(Graphics g,string text,Font font,Color color,float x,float y)
        {
            using(var brush=new SolidBrush(color))
            using(var layout=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center})
                g.DrawString(text,font,brush,x,y,layout);
        }
        private void DimensionValue(Graphics g,Font font,float a,float b,float width,float y,
            Color color,string text,float u)
        {
            float size=g.MeasureString(text,font).Width;
            float x=(a+b)*0.5f;
            float labelY=y-16*u;
            if(b-a<size+9*u)
            {
                // Keep small values legible even if the cut almost touches an end.
                float inset=0.5f*size+7*u;
                x=a==0?inset:width-inset;
                labelY=y+23*u;
                float tip=(a+b)/2;
                using(var leader=new Pen(color,1.1f*u))
                    g.DrawLines(leader,new[]{new PointF(tip,y+2*u),new PointF(tip,y+10*u),
                        new PointF(x,y+10*u)});
            }
            using(var paper=new SolidBrush(BackColor))
                g.FillRectangle(paper,x-size/2,labelY-font.Height/2,size,font.Height);
            Caption(g,text,font,color,x,labelY);
        }
        private void Chain(Graphics g,float width,float split,float y,bool reverse,bool attached,float u)
        {
            var first=reverse?RightInk:LeftInk;
            var second=reverse?LeftInk:RightInk;
            string a=Millimetres(reverse?s.Length-s.Cut:s.Cut);
            string b=Millimetres(reverse?s.Cut:s.Length-s.Cut);
            using(var extension=new Pen(Witness,1.1f*u))
            {
                float from=attached?15*u:y-10*u;
                g.DrawLine(extension,0,from,0,y+9*u);
                g.DrawLine(extension,width,from,width,y+9*u);
                g.DrawLine(extension,split,attached?30*u:from,split,y+9*u);
            }
            Span(g,0,split,y,u,first);
            Span(g,split,width,y,u,second);
            using(var font=new Font("Segoe UI",11f,FontStyle.Bold))
            {
                DimensionValue(g,font,0,split,width,y,first,a,u);
                DimensionValue(g,font,split,width,width,y,second,b,u);
            }
        }
        private void PaintDimensions(Graphics g,PointF start,PointF end)
        {
            float u=Unit;
            var save=g.Save();
            try
            {
                g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                double x=end.X-start.X,y=end.Y-start.Y;
                float length=(float)Math.Sqrt(x*x+y*y);
                bool reverse=Math.Abs(x)<0.001?y>0:x<0;
                PointF left=reverse?end:start;
                if(reverse){x=-x;y=-y;}
                float split=(float)(length*(reverse?1-s.Cut/s.Length:s.Cut/s.Length));
                float drop=72*u;
                bool attached=s.Outline.Count==2 && length>=180*u;
                if(attached)
                {
                    var safe=new RectangleF(12*u,15*u,Width-24*u,Height-27*u);
                    float nx=(float)(-y/length),ny=(float)(x/length);
                    foreach(var p in new[]{start,end})
                    {
                        if(!safe.Contains(p.X+nx*(drop+9*u),p.Y+ny*(drop+9*u)) ||
                           !safe.Contains(p.X-nx*32*u,p.Y-ny*32*u))attached=false;
                    }
                }
                if(attached)
                {
                    g.TranslateTransform(left.X,left.Y);
                    g.RotateTransform((float)(Math.Atan2(y,x)*180/Math.PI));
                    Caption(g,reverse?"Конец":"Начало",Font,Ink,0,split<38*u?-40*u:-27*u);
                    Caption(g,reverse?"Начало":"Конец",Font,Ink,length,(length-split)<38*u?-40*u:-27*u);
                    Chain(g,length,split,drop,reverse,true,u);
                }
                else
                {
                    // A curved axis has no single dimension direction. Use an
                    // unfolded chain by true length, not the chord of the curve.
                    Caption(g,"Начало",Font,Ink,start.X,start.Y+26*u);
                    Caption(g,"Конец",Font,Ink,end.X,end.Y-26*u);
                    float inset=Math.Min(64*u,Width/8f);
                    float w=Width-2*inset;
                    g.TranslateTransform(inset,Height-48*u);
                    using(var paper=new SolidBrush(BackColor))
                        g.FillRectangle(paper,-21*u,-32*u,w+42*u,72*u);
                    Chain(g,w,(float)(w*(reverse?1-s.Cut/s.Length:s.Cut/s.Length)),0,reverse,false,u);
                }
            }
            finally {g.Restore(save);}
        }
    }
}
