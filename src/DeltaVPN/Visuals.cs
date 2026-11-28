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
        for(int i=0;i<points.Length;i++){for(int j=i+1;j<points.Length;j++){double x=points[i].X-points[j].X,y=points[i].Y-points[j].Y;if(x*x+y*y<26000)d.DrawLine(line,points[i],points[j]);}d.DrawEllipse(new RadialGradientBrush(Color.FromArgb(130,55,160,255),Colors.Transparent),null,points[i],8,8);d.DrawEllipse(node,null,points[i],2.2,2.2);}
    }
}
public sealed class PowerControl:Button {
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(33)};
    bool connected,changing,failed;
    public PowerControl(){
        Background=Brushes.Transparent;BorderThickness=new Thickness(0);Focusable=true;Cursor=System.Windows.Input.Cursors.Hand;
        // A real button retains keyboard and accessibility support, with custom drawing.
        var template=new ControlTemplate(typeof(Button));var hit=new FrameworkElementFactory(typeof(Border));hit.SetValue(Border.BackgroundProperty,Brushes.Transparent);template.VisualTree=hit;Template=template;
        timer.Tick+=(_,_)=>InvalidateVisual();IsVisibleChanged+=(_,_)=>UpdateTimer();Loaded+=(_,_)=>UpdateTimer();Unloaded+=(_,_)=>timer.Stop();
    }
    public void State(bool on,bool transition,bool error=false){connected=on;changing=transition;failed=error;UpdateTimer();InvalidateVisual();}
    public void Pause(){timer.Stop();}
    public void Resume()=>UpdateTimer();
    void UpdateTimer(){if(IsVisible&&IsLoaded&&(connected||changing)&&SystemParameters.ClientAreaAnimation)timer.Start();else timer.Stop();}
    static Brush B(string hex)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    static Brush A(byte alpha,byte r,byte g,byte b)=>new SolidColorBrush(Color.FromArgb(alpha,r,g,b));
    protected override void OnRender(DrawingContext dc){
        base.OnRender(dc);double scale=Math.Min(ActualWidth,ActualHeight)/260;if(scale<=0)return;
        dc.PushTransform(new TranslateTransform(ActualWidth/2,ActualHeight/2));dc.PushTransform(new ScaleTransform(scale,scale));
        double t=SystemParameters.ClientAreaAnimation?(Environment.TickCount64%4200)/4200.0:0;
        Color accent=failed?Color.FromRgb(255,74,102):connected?Color.FromRgb(43,242,130):Color.FromRgb(40,210,255);
        Brush Glow(byte alpha)=>new SolidColorBrush(Color.FromArgb(alpha,accent.R,accent.G,accent.B));
        if(connected||changing||failed){
            var halo=new RadialGradientBrush(Color.FromArgb(70,accent.R,accent.G,accent.B),Color.FromArgb(0,accent.R,accent.G,accent.B));dc.DrawEllipse(halo,null,new Point(),130,130);
            for(int i=0;i<3;i++){double phase=(t+i/3.0)%1;dc.DrawEllipse(null,new Pen(Glow((byte)(110*(1-phase))),1.3),new Point(),78+phase*49,78+phase*49);}
            for(int i=0;i<2;i++){double radius=95+i*19;dc.DrawEllipse(null,new Pen(Glow(75),1),new Point(),radius,radius);
                for(int n=0;n<2;n++){double angle=(t*(i==0?1:-1)+n*.5+i*.17)*Math.PI*2;var p=new Point(radius*Math.Cos(angle),radius*Math.Sin(angle));dc.DrawEllipse(Glow(40),null,p,9,9);dc.DrawEllipse(Glow(130),null,p,5,5);dc.DrawEllipse(B("#D9FFFF"),null,p,2.8,2.8);}}
        }
        var face=new RadialGradientBrush();face.GradientOrigin=new Point(.33,.22);face.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(failed?"#FF8295":connected?"#ADFFCA":"#568EF1"),0));face.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(failed?"#D52343":connected?"#14C85E":"#1160DF"),.4));face.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(failed?"#700920":connected?"#005125":"#06317C"),1));
        if(connected||changing)for(int i=6;i>=1;i--)dc.DrawEllipse(null,new Pen(Glow((byte)(12+i*3)),i*3),new Point(),80,80);
        dc.DrawEllipse(face,new Pen(B(failed?"#FF6984":connected?"#4AFF91":"#5D88D6"),connected?3.5:1.5),new Point(),76,76);
        dc.DrawEllipse(null,new Pen(Glow(125),1),new Point(),71,71);
        var gloss=new LinearGradientBrush(Color.FromArgb(65,255,255,255),Colors.Transparent,90);dc.DrawEllipse(gloss,null,new Point(0,-31),64,36);
        var path=Geometry.Parse("M-19,-19 A26,26 0 1 0 19,-19 M0,-35 L0,-8");var pen=new Pen(Brushes.White,7){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};dc.DrawGeometry(null,pen,path);
        if(IsPressed)dc.DrawEllipse(A(35,255,255,255),null,new Point(),76,76);
        dc.Pop();dc.Pop();
    }
}
public sealed class FlagView:FrameworkElement {
    public static readonly DependencyProperty CountryProperty=DependencyProperty.Register(nameof(Country),typeof(string),typeof(FlagView),new FrameworkPropertyMetadata("",FrameworkPropertyMetadataOptions.AffectsRender));
    public string Country{get=>(string)GetValue(CountryProperty);set=>SetValue(CountryProperty,value);}
    static Brush B(string s)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));
    protected override void OnRender(DrawingContext dc){
        double w=ActualWidth,h=ActualHeight;if(w<=0||h<=0)return;
        void R(string c,double x,double y,double a,double b)=>dc.DrawRectangle(B(c),null,new Rect(x*w,y*h,a*w,b*h));
        dc.PushClip(new RectangleGeometry(new Rect(0,0,w,h),2,2));
        switch(Country){
            case "DE":R("#151515",0,0,1,1.0/3);R("#E02030",0,1.0/3,1,1.0/3);R("#FFD53B",0,2.0/3,1,1.0/3);break;
            case "NL":R("#BA233A",0,0,1,1.0/3);R("#FFFFFF",0,1.0/3,1,1.0/3);R("#214787",0,2.0/3,1,1.0/3);break;
            case "FI":R("#FFFFFF",0,0,1,1);R("#174887",0,.39,1,.22);R("#174887",.3,0,.16,1);break;
            case "FR":R("#244B9B",0,0,1.0/3,1);R("#FFFFFF",1.0/3,0,1.0/3,1);R("#E43543",2.0/3,0,1.0/3,1);break;
            case "GB":R("#153C82",0,0,1,1);dc.DrawLine(new Pen(Brushes.White,4),new Point(0,0),new Point(w,h));dc.DrawLine(new Pen(Brushes.White,4),new Point(w,0),new Point(0,h));dc.DrawLine(new Pen(B("#CC273B"),1.5),new Point(0,0),new Point(w,h));dc.DrawLine(new Pen(B("#CC273B"),1.5),new Point(w,0),new Point(0,h));R("#FFFFFF",0,.33,1,.34);R("#FFFFFF",.38,0,.24,1);R("#CC273B",0,.42,1,.16);R("#CC273B",.44,0,.12,1);break;
            case "US":for(int i=0;i<13;i++)R(i%2==0?"#BA2940":"#FFFFFF",0,i/13.0,1,1/13.0);R("#23477B",0,0,.45,7/13.0);for(int i=0;i<4;i++)for(int j=0;j<3;j++)dc.DrawEllipse(Brushes.White,null,new Point(w*(.06+i*.1),h*(.09+j*.15)),.6,.6);break;
            default:var pen=new Pen(B("#79BFEA"),1);dc.DrawEllipse(null,pen,new Point(w/2,h/2),h*.43,h*.43);dc.DrawEllipse(null,pen,new Point(w/2,h/2),h*.21,h*.43);dc.DrawLine(pen,new Point(w/2-h*.43,h/2),new Point(w/2+h*.43,h/2));break;
        }dc.Pop();
    }
}
public sealed class SignalView:FrameworkElement {
    public static readonly DependencyProperty LatencyProperty=DependencyProperty.Register(nameof(Latency),typeof(int),typeof(SignalView),new FrameworkPropertyMetadata(-1,FrameworkPropertyMetadataOptions.AffectsRender));
    public int Latency{get=>(int)GetValue(LatencyProperty);set=>SetValue(LatencyProperty,value);}
    protected override void OnRender(DrawingContext dc){
        int bars=Latency<=0?0:Latency<=120?4:Latency<=250?3:Latency<=450?2:1;
        for(int i=0;i<4;i++){double h=ActualHeight*(.3+.21*i);var c=i<bars?Color.FromRgb(43,225,193):Color.FromRgb(48,76,104);dc.DrawRoundedRectangle(new SolidColorBrush(c),null,new Rect(i*ActualWidth/4,ActualHeight-h,ActualWidth/5,h),1,1);}
    }
}