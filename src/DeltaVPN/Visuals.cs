using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace DeltaVPN;
public sealed class DeltaLogo:FrameworkElement {
    protected override void OnRender(DrawingContext dc){
        double z=Math.Min(ActualWidth,ActualHeight)/100; if(z<=0)return;dc.PushTransform(new ScaleTransform(z,z));
        dc.DrawEllipse(Brushes.White,null,new Point(50,50),49,49);
        var g=Geometry.Parse("M51,23 L63,23 C80,23 89,35 89,50 C89,68 75,79 58,79 L37,79 L42,66 L25,66 L29,55 L15,55 L19,44 L34,44 L38,35 L49,35 L45,46 L35,46 L32,55 L57,55 L53,66 C66,66 76,60 76,50 C76,42 70,36 63,36 L59,46 L45,46 Z");
        dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(41,47,54)),null,g);dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(233,120,40)),null,Geometry.Parse("M65,45 Q75,45 64,56 L61,56 Z"));dc.Pop();
    }
}
public sealed class NetworkBackdrop:FrameworkElement {
    static readonly Pen line=new(new SolidColorBrush(Color.FromArgb(42,75,145,249)),1);
    static readonly Brush node=new SolidColorBrush(Color.FromArgb(125,113,184,255));
    protected override void OnRender(DrawingContext d){
        var r=new Random(2026);var points=new Point[65];
        for(int i=0;i<points.Length;i++)points[i]=new Point(r.NextDouble()*ActualWidth,r.NextDouble()*ActualHeight);
        for(int i=0;i<points.Length;i++){for(int j=i+1;j<points.Length;j++){double x=points[i].X-points[j].X,y=points[i].Y-points[j].Y;if(x*x+y*y<26000)d.DrawLine(line,points[i],points[j]);}d.DrawEllipse(node,null,points[i],2.3,2.3);}
    }
}
public sealed class PowerControl:Button {
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(33)};
    bool connected,changing;
    public PowerControl(){
        Background=Brushes.Transparent;BorderThickness=new Thickness(0);Focusable=true;Cursor=System.Windows.Input.Cursors.Hand;
        // A real button retains keyboard and accessibility support, with custom drawing.
        var template=new ControlTemplate(typeof(Button));template.VisualTree=new FrameworkElementFactory(typeof(Border));Template=template;
        timer.Tick+=(_,_)=>InvalidateVisual();IsVisibleChanged+=(_,_)=>UpdateTimer();Loaded+=(_,_)=>UpdateTimer();Unloaded+=(_,_)=>timer.Stop();
    }
    public void State(bool on,bool transition){connected=on;changing=transition;UpdateTimer();InvalidateVisual();}
    public void Pause(){timer.Stop();}
    public void Resume()=>UpdateTimer();
    void UpdateTimer(){if(IsVisible&&IsLoaded&&(connected||changing)&&SystemParameters.ClientAreaAnimation)timer.Start();else timer.Stop();}
    static Brush B(string hex)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    static Brush A(byte alpha,byte r,byte g,byte b)=>new SolidColorBrush(Color.FromArgb(alpha,r,g,b));
    protected override void OnRender(DrawingContext dc){
        base.OnRender(dc);double scale=Math.Min(ActualWidth,ActualHeight)/260;if(scale<=0)return;
        dc.PushTransform(new TranslateTransform(ActualWidth/2,ActualHeight/2));dc.PushTransform(new ScaleTransform(scale,scale));
        double t=SystemParameters.ClientAreaAnimation?(Environment.TickCount64%4200)/4200.0:0;
        if(connected||changing){
            var halo=new RadialGradientBrush(Color.FromArgb(70,0,136,255),Color.FromArgb(0,0,136,255));dc.DrawEllipse(halo,null,new Point(),130,130);
            for(int i=0;i<3;i++){double phase=(t+i/3.0)%1;dc.DrawEllipse(null,new Pen(A((byte)(110*(1-phase)),40,210,255),1.3),new Point(),78+phase*49,78+phase*49);}
            for(int i=0;i<2;i++){double radius=95+i*16;dc.DrawEllipse(null,new Pen(A(75,55,213,255),1),new Point(),radius,radius);
                for(int n=0;n<2;n++){double angle=(t*(i==0?1:-1)+n*.5+i*.17)*Math.PI*2;var p=new Point(radius*Math.Cos(angle),radius*Math.Sin(angle));dc.DrawEllipse(A(40,0,221,255),null,p,9,9);dc.DrawEllipse(A(130,0,221,255),null,p,5,5);dc.DrawEllipse(B("#D9FFFF"),null,p,2.8,2.8);}}
        }
        var face=new RadialGradientBrush();face.GradientOrigin=new Point(.33,.22);face.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(connected?"#73DFFF":"#568EF1"),0));face.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#1160DF"),.4));face.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#06317C"),1));
        if(connected)dc.DrawEllipse(null,new Pen(A(75,0,207,255),10),new Point(),80,80);
        dc.DrawEllipse(face,new Pen(B(connected?"#4AF1FF":"#5D88D6"),connected?3.5:1.5),new Point(),76,76);
        dc.DrawEllipse(null,new Pen(A(125,158,237,255),1),new Point(),71,71);
        var gloss=new LinearGradientBrush(Color.FromArgb(65,255,255,255),Colors.Transparent,90);dc.DrawEllipse(gloss,null,new Point(0,-31),64,36);
        var path=Geometry.Parse("M-19,-19 A26,26 0 1 0 19,-19 M0,-35 L0,-8");var pen=new Pen(Brushes.White,7){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};dc.DrawGeometry(null,pen,path);
        if(IsPressed)dc.DrawEllipse(A(35,255,255,255),null,new Point(),76,76);
        dc.Pop();dc.Pop();
    }
}