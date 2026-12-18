using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace RengaCutter
{
    internal sealed class CutDialog:Form
    {
        private readonly Sketch s;
        private readonly Plot plot;
        private readonly Button apply,undo,clear;
        private readonly NumericUpDown distance;
        private readonly Label state;
        private bool syncing;
        private bool Floor {get{return s.Kind==Kind.Floor;}}
        private static readonly Color Ink=Color.FromArgb(35,57,75);
        private static readonly Color Accent=Color.FromArgb(0,110,124);

        internal CutDialog(Sketch sketch)
        {
            s=sketch;
            bool beam=s.Kind==Kind.Beam;
            Text=Plugin.Title+"   /   "+(Floor?"Перекрытие":beam?"Балка":"Стена");
            Font=new Font("Segoe UI",9.25f);
            AutoScaleMode=AutoScaleMode.Font;
            BackColor=Color.White;
            ForeColor=Ink;
            StartPosition=FormStartPosition.CenterScreen;
            MinimumSize=new Size(760,525);
            ClientSize=new Size(910,Floor?630:538);
            ShowInTaskbar=false;
            MinimizeBox=false;
            KeyPreview=true;
            plot=new Plot(s){Dock=DockStyle.Fill,Margin=new Padding(0)};
            plot.Edited=RefreshPlan;
            int pad=Floor?4:9;
            var bar=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=new Padding(0),Padding=new Padding(0,pad,0,0)};
            if(Floor)
            {
                undo=Btn("Убрать точку",delegate {plot.Undo();});
                clear=Btn("Очистить",delegate {s.Path.Clear();RefreshPlan();});
                bar.Controls.Add(undo);bar.Controls.Add(clear);
                bar.Controls.Add(Btn("Вписать",delegate{plot.Fit();}));
                bar.Controls.Add(new Label{AutoSize=true,Text="Колесо — масштаб   •   Зажать колесо — сдвиг",
                    ForeColor=Color.SlateGray,Margin=new Padding(10,10,0,0)});
            }
            else
            {
                bar.Controls.Add(new Label {AutoSize=true,Text="От начала, мм",Margin=new Padding(0,10,6,0)});
                distance=new NumericUpDown{Minimum=1,Maximum=Math.Max(1,(decimal)(s.Length-1)),
                    DecimalPlaces=0,Increment=1,Width=122,Margin=new Padding(0,7,8,0)};
                distance.ValueChanged+=delegate{if(!syncing){s.Cut=WholeMillimeters((double)distance.Value,s.Length);RefreshPlan();}};
                bar.Controls.Add(distance);
                bar.Controls.Add(Btn("Пополам",delegate {s.Cut=s.Length/2;RefreshPlan();}));
            }
            var bottom=new Panel{Dock=DockStyle.Fill,Margin=new Padding(0)};
            var buttons=new FlowLayoutPanel{Dock=DockStyle.Right,Width=238,Padding=new Padding(0,pad,0,0),FlowDirection=FlowDirection.RightToLeft};
            apply=Btn("Разделить",delegate{if(apply.Enabled)DialogResult=DialogResult.OK;});
            apply.Width=120;apply.BackColor=Accent;apply.ForeColor=Color.White;
            apply.FlatAppearance.BorderSize=0;apply.Font=new Font(Font,FontStyle.Bold);
            var cancel=Btn("Отмена",delegate{DialogResult=DialogResult.Cancel;});
            buttons.Controls.Add(apply);buttons.Controls.Add(cancel);
            if(Floor)
            {
                state=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
                bottom.Controls.Add(state);
            }
            else bottom.Controls.Add(bar);
            bottom.Controls.Add(buttons);
            CancelButton=cancel;
            var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=Floor?5:2,Padding=new Padding(18,Floor?8:16,18,10)};
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            foreach(int height in (Floor?new int[]{44,31,0,48,50}:new int[]{0,50}))
                grid.RowStyles.Add(height==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,height));
            if(Floor)
            {
                var header=new Panel{Dock=DockStyle.Fill};
                header.Controls.Add(new Label {Dock=DockStyle.Fill,Text="Линия реза",
                    Font=new Font("Segoe UI",14,FontStyle.Bold),TextAlign=ContentAlignment.MiddleLeft});
                header.Controls.Add(new Label{Dock=DockStyle.Right,Width=320,Text=s.Summary,ForeColor=Color.SlateGray,TextAlign=ContentAlignment.MiddleRight});
                grid.Controls.Add(header,0,0);
                grid.Controls.Add(new Label {Dock=DockStyle.Fill,Text="Укажите точки от края до края или за контуром. Shift — по осям, правая кнопка — убрать точку."},0,1);
                grid.Controls.Add(bar,0,3);
            }
            grid.Controls.Add(plot,0,Floor?2:0);
            grid.Controls.Add(bottom,0,Floor?4:1);
            Controls.Add(grid);
            RefreshPlan();
        }

        internal static double WholeMillimeters(double position,double length)
        {
            return Math.Max(1,Math.Min(Math.Floor(length-1),Math.Round(position,MidpointRounding.AwayFromZero)));
        }

        private Button Btn(string text,EventHandler handler)
        {
            var b=new Button {Text=text,FlatStyle=FlatStyle.Flat,Size=new Size(103,32),Margin=new Padding(0,3,7,0),
                Cursor=Cursors.Hand,BackColor=Color.White,ForeColor=Ink};
            b.FlatAppearance.BorderColor=Color.FromArgb(190,205,214);
            b.Click+=handler;
            return b;
        }
        protected override bool ProcessCmdKey(ref Message m,Keys key)
        {
            if(Floor && (key==Keys.Back || key==(Keys.Control|Keys.Z))) {plot.Undo();return true;}
            if(!Floor && key==Keys.Home && !distance.ContainsFocus){plot.Fit();return true;}
            return base.ProcessCmdKey(ref m,key);
        }
        private void RefreshPlan()
        {
            if(Floor)
            {
                s.Parts=null;s.Plan=null;
                undo.Enabled=clear.Enabled=s.Path.Count>0;
                string hint=s.Path.Count==0?"Начните с первой точки на границе или за контуром.":"Укажите следующую точку.";
                if(s.Path.Count>=2)
                {
                    try {s.UpdateFloor();}
                    catch(InvalidOperationException e) {hint=e.Message;}
                }
                apply.Enabled=s.Parts!=null;
                state.Text=s.Parts==null?hint:String.Format("Две части     {0:0.###} м²   +   {1:0.###} м²     •     Точек {2}",
                    Math.Abs(Geo.Area(s.Parts.A))/1e6,Math.Abs(Geo.Area(s.Parts.B))/1e6,s.Path.Count);
                if(s.Plan!=null) state.Text=String.Format("Чистая площадь   {0:0.###} м²  +  {1:0.###} м²     •     На резе {2}     •     Отдельно {3}",
                    s.Plan.AreaA/1e6,s.Plan.AreaB/1e6,s.Plan.Crossed.Count,s.Voids.Count-s.Plan.Crossed.Count);
            }
            else
            {
                syncing=true;
                // Keep the exact midpoint internally. An explicit integer typed
                // over its rounded display must still update the geometry.
                try {distance.Value=Math.Min(distance.Maximum,Math.Max(distance.Minimum,(decimal)s.Cut));}
                finally {syncing=false;}
                apply.Enabled=s.Cut>=1 && s.Length-s.Cut>=1;
            }
            if(Floor)state.ForeColor=apply.Enabled?Accent:Color.FromArgb(153,85,29);
            plot.Invalidate();
        }
    }

    internal sealed partial class Plot:Panel
    {
        internal Action Edited;
        private readonly Sketch s;
        private readonly double minX,minY,maxX,maxY;
        private double scale,dx,dy;
        private Pt? hover;
        private Point? drag;
        private static readonly Color Ink=Color.FromArgb(45,74,94), Cut=Color.FromArgb(210,81,33);
        private static readonly Color FirstColor=Color.FromArgb(6,134,139), SecondColor=Color.FromArgb(56,101,184);

        internal Plot(Sketch sketch)
        {
            s=sketch;
            DoubleBuffered=true;ResizeRedraw=true;
            BackColor=Color.FromArgb(246,249,251);Cursor=Cursors.Cross;
            minX=s.Outline.Min(p=>p.X);minY=s.Outline.Min(p=>p.Y);
            maxX=s.Outline.Max(p=>p.X);maxY=s.Outline.Max(p=>p.Y);
            SetStyle(ControlStyles.Selectable,true);
            Fit();
        }
        protected override void OnResize(EventArgs e) {base.OnResize(e);Fit();}
        internal void Fit()
        {
            scale=Math.Min(Math.Max(1,Width-146)/Math.Max(0.01,maxX-minX),Math.Max(1,Height-100)/Math.Max(0.01,maxY-minY));
            dx=Width/2.0;dy=Height/2.0;
            if(s.Kind!=Kind.Floor)FitDimensions();
            hover=null;Invalidate();
        }
        private PointF ScreenPt(Pt v) {return new PointF((float)(dx+(v.X-(minX+maxX)/2)*scale),(float)(dy-(v.Y-(minY+maxY)/2)*scale));}
        private Pt ModelPt(Point p) {return new Pt((p.X-dx)/scale+(minX+maxX)/2,(dy-p.Y)/scale+(minY+maxY)/2);}
        private Pt Snap(Point p)
        {
            Pt v=ModelPt(p);
            bool ortho=(ModifierKeys&Keys.Shift)!=0 && s.Path.Count>0;
            bool horizontal=false;
            if(ortho)
            {
                Pt from=s.Path.Last();
                horizontal=Math.Abs(from.X-v.X)>=Math.Abs(from.Y-v.Y);
                if(horizontal)v.Y=from.Y;else v.X=from.X;
            }
            Pt best=v;
            double tol=10/scale;
            for(int i=0;i<s.Outline.Count;i++)
            {
                var a=s.Outline[i]; var b=s.Outline[(i+1)%s.Outline.Count];
                if(!ortho && a.Near(v,8/scale))return a;
                double t=Geo.Fraction(v,a,b);
                if(ortho)
                {
                    double span=horizontal ? b.Y-a.Y:b.X-a.X;
                    if(Math.Abs(span)<Geo.Eps)continue;
                    t=(horizontal?v.Y-a.Y:v.X-a.X)/span;
                    if(t<0 || t>1)continue;
                }
                var q=Geo.At(a,b,t);double d=(v-q).Length;
                if(d<tol){best=q;tol=d;}
            }
            return best;
        }
        internal void Undo()
        {
            if(s.Path.Count>0){s.Path.RemoveAt(s.Path.Count-1);hover=null;Edited();}
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);Focus();
            if(e.Button==MouseButtons.Middle){drag=e.Location;Capture=true;Cursor=Cursors.SizeAll;return;}
            if(e.Button==MouseButtons.Right && s.Kind==Kind.Floor){Undo();return;}
            if(e.Button!=MouseButtons.Left)return;
            if(s.Kind==Kind.Floor)
            {
                var v=Snap(e.Location);
                if(s.Path.Count==0 || !s.Path.Last().Near(v))s.Path.Add(v);
                hover=null;
            }
            else
            {
                Pt v=ModelPt(e.Location);
                double best=double.MaxValue;
                for(int i=0;i+1<s.Outline.Count;i++)
                {
                    var a=s.Outline[i];var b=s.Outline[i+1];
                    double t=Geo.Fraction(v,a,b), d=(v-Geo.At(a,b,t)).Length;
                    if(d<best){best=d;s.Cut=CutDialog.WholeMillimeters((i+t)*s.Length/(s.Outline.Count-1),s.Length);}
                }
            }
            Edited();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if(e.Button==MouseButtons.Middle){drag=null;Capture=false;Cursor=Cursors.Cross;}
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if(drag.HasValue)
            {
                dx+=e.X-drag.Value.X;dy+=e.Y-drag.Value.Y;drag=e.Location;hover=null;
            }
            else if(s.Kind==Kind.Floor)hover=Snap(e.Location);
            Invalidate();
        }
        protected override void OnMouseLeave(EventArgs e){hover=null;Invalidate();base.OnMouseLeave(e);}
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            double k=e.Delta>0?1.2:1/1.2;
            if(scale*k<1e-8 || scale*k*Math.Max(maxX-minX,maxY-minY)>200000)return;
            dx=e.X+(dx-e.X)*k;dy=e.Y+(dy-e.Y)*k;scale*=k;hover=null;Invalidate();
        }

        private void Dot(Graphics g,Pt v,Color color,float r)
        {
            var p=ScreenPt(v);
            using(var b=new SolidBrush(color))g.FillEllipse(b,p.X-r,p.Y-r,r*2,r*2);
            g.DrawEllipse(Pens.White,p.X-r,p.Y-r,r*2,r*2);
        }
        private void RegionFill(Graphics g,List<Pt> p,Color color)
        {
            using(var b=new SolidBrush(Color.FromArgb(62,color)))g.FillPolygon(b,p.Select(ScreenPt).ToArray());
        }
        private void PaintFloor(Graphics g)
        {
            if(s.Parts==null)RegionFill(g,s.Outline,Color.FromArgb(116,153,176));
            else { RegionFill(g,s.Parts.A,FirstColor); RegionFill(g,s.Parts.B,SecondColor); }
            using(var p=new Pen(Ink,2))g.DrawPolygon(p,s.Outline.Select(ScreenPt).ToArray());
            foreach(var a in s.Outline)Dot(g,a,Ink,3);
            foreach(var hole in s.Voids)
            {
                var polygon=hole.Ring.Select(ScreenPt).ToArray();
                bool cut=s.Plan!=null && s.Plan.Crossed.Contains(hole.Id);
                using(var fill=new SolidBrush(Color.White))g.FillPolygon(fill,polygon);
                using(var edge=new Pen(cut?Cut:Ink,2))g.DrawPolygon(edge,polygon);
            }
            using(var line=new Pen(Cut,2))
            {
                line.DashStyle=DashStyle.Dash;
                if(s.Path.Count>=2)g.DrawLines(line,s.Path.Select(ScreenPt).ToArray());
                if(s.Parts!=null)
                {
                    line.DashStyle=DashStyle.Solid;line.Width=3;
                    var saved=g.Save();
                    if(s.Plan!=null)
                    {
                        foreach(var hole in s.Voids.Where(h=>s.Plan.Crossed.Contains(h.Id)))
                            using(var skip=new GraphicsPath())
                            {
                                skip.AddPolygon(hole.Ring.Select(ScreenPt).ToArray());
                                g.SetClip(skip,CombineMode.Exclude);
                            }
                    }
                    g.DrawLines(line,s.Parts.Seam.Select(ScreenPt).ToArray());
                    g.Restore(saved);
                }
                else if(s.Path.Count!=0 && hover.HasValue)g.DrawLine(line,ScreenPt(s.Path.Last()),ScreenPt(hover.Value));
            }
            foreach(var a in s.Path)Dot(g,a,Cut,5);
            if(hover.HasValue)Dot(g,hover.Value,Cut,4);
        }
        private void PaintAxis(Graphics g)
        {
            var span=s.Cut/s.Length*(s.Outline.Count-1);
            int pos=Math.Min(s.Outline.Count-2,(int)span);
            var at=Geo.At(s.Outline[pos],s.Outline[pos+1],span-pos);
            float width=16;
            using(var a=new Pen(FirstColor,width))
            using(var b=new Pen(SecondColor,width))
            {
                a.LineJoin=b.LineJoin=LineJoin.Round;
                g.DrawLines(a,s.Outline.Take(pos+1).Concat(new[]{at}).Select(ScreenPt).ToArray());
                g.DrawLines(b,new[]{at}.Concat(s.Outline.Skip(pos+1)).Select(ScreenPt).ToArray());
            }
            Pt axis=s.Outline[pos+1]-s.Outline[pos];
            var n=new Pt(-axis.Y,axis.X)*((width/2+16)/Math.Max(Geo.Eps,axis.Length)/scale);
            using(var p=new Pen(Cut,3))g.DrawLine(p,ScreenPt(at+n),ScreenPt(at-n));
            Dot(g,at,Cut,6);
            PaintDimensions(g,ScreenPt(s.Outline[0]),ScreenPt(s.Outline.Last()));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);var g=e.Graphics;
            double step=Math.Pow(10,Math.Ceiling(Math.Log10(20/scale)));
            if(step*scale>100)step/=5;else if(step*scale>50)step/=2;
            double pixels=step*scale;
            var zero=ScreenPt(new Pt(minX,minY));
            using(var grid=new Pen(Color.FromArgb(228,235,240)))
            {
                for(double x=zero.X%pixels;x<Width;x+=pixels)g.DrawLine(grid,(float)x,0,(float)x,Height);
                for(double y=zero.Y%pixels;y<Height;y+=pixels)g.DrawLine(grid,0,(float)y,Width,(float)y);
            }
            g.SmoothingMode=SmoothingMode.AntiAlias;
            if(s.Kind==Kind.Floor)PaintFloor(g);else PaintAxis(g);
            using(var pen=new Pen(Color.FromArgb(201,214,222)))g.DrawRectangle(pen,0,0,Width-1,Height-1);
            TextRenderer.DrawText(g,"Сетка "+step.ToString("0.###")+" мм",Font,new Point(10,9),Color.SlateGray,BackColor);
            if(s.Kind!=Kind.Floor && !String.IsNullOrEmpty(s.Summary))
                TextRenderer.DrawText(g,s.Summary,Font,new Rectangle(Width/3,9,Width*2/3-10,Font.Height+4),
                    Color.SlateGray,BackColor,TextFormatFlags.Right|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
        }
    }
}
