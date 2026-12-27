// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Rech {
internal static partial class PaintKit {
    public static Font Font(int px,bool semi=false) {return new Font(semi?"Segoe UI Semibold":"Segoe UI",px,FontStyle.Regular,GraphicsUnit.Pixel);}
    public static GraphicsPath Round(RectangleF r,float d) {
        var p=new GraphicsPath();d*=2;
        p.AddArc(r.X,r.Y,d,d,180,90);p.AddArc(r.Right-d,r.Y,d,d,270,90);
        p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.X,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
    }
    public static void Box(Graphics g,Color c,float x,float y,float w,float h,float rad) {
        using(var path=Round(new RectangleF(x,y,w,h),rad))using(var b=new SolidBrush(c))g.FillPath(b,path);
    }
    public static void String(Graphics g,string s,Font font,Color c,float x,float y,float w,float h,bool center=false) {
        using(var fmt=new StringFormat(StringFormatFlags.NoWrap))using(var b=new SolidBrush(c)) {
            fmt.LineAlignment=StringAlignment.Center;fmt.Alignment=center?StringAlignment.Center:StringAlignment.Near;
            fmt.Trimming=StringTrimming.EllipsisCharacter;g.DrawString(s,font,b,new RectangleF(x,y,w,h),fmt);
        }
    }
    public static void Setup(Graphics g,bool layered=false){
        g.SmoothingMode=SmoothingMode.AntiAlias;
        // ClearType is only appropriate on opaque surfaces, not the alpha-blended strip.
        g.TextRenderingHint=layered?TextRenderingHint.AntiAliasGridFit:TextRenderingHint.ClearTypeGridFit;
    }
    static readonly PointF[] gear=GearOutline();
    static PointF[] GearOutline(){
        PointF[] tooth={new PointF(-2,-6.2f),new PointF(-1.35f,-8.4f),new PointF(1.35f,-8.4f),new PointF(2,-6.2f)};
        var points=new PointF[8*tooth.Length];
        for(int i=0;i<8;i++){
            double angle=i*Math.PI/4,c=Math.Cos(angle),s=Math.Sin(angle);
            for(int j=0;j<tooth.Length;j++){
                var t=tooth[j];
                points[i*tooth.Length+j]=new PointF((float)(t.X*c-t.Y*s),(float)(t.X*s+t.Y*c));
            }
        }
        return points;
    }
    public static void Glyph(Graphics g,string icon,float x,float y, Color color, float scale=1){
        var state=g.Save();g.TranslateTransform(x,y);g.ScaleTransform(scale,scale);
        using(var p=new Pen(color,1.55f)) {
            p.StartCap=p.EndCap=LineCap.Round;p.LineJoin=LineJoin.Round;
            switch(icon){
            case "min":g.DrawLine(p,-5,0,5,0);break;
            case "cross":g.DrawLine(p,-5,-5,5,5);g.DrawLine(p,-5,5,5,-5);break;
            case "check":p.Width=1.95f;g.DrawLines(p,new PointF[]{new PointF(-5.3f,0),new PointF(-1.6f,3.8f),new PointF(5.5f,-3.9f)});break;
            case "back":g.DrawLine(p,-7,0,7,0);g.DrawLine(p,-7,0,-1,-6);g.DrawLine(p,-7,0,-1,6);break;
            case "more":g.DrawLine(p,-2,-4,2,0);g.DrawLine(p,-2,4,2,0);break;
            case "settings":g.DrawPolygon(p,gear);g.DrawEllipse(p,-2.8f,-2.8f,5.6f,5.6f);break;
            case "search":g.DrawEllipse(p,-7,-7,11,11);g.DrawLine(p,3,3,7,7);break;
            case "copy":using(var q=Round(new RectangleF(-3,-3,10,11),2.1f))g.DrawPath(p,q);
                g.DrawLine(p,-7,3,-7,-5);g.DrawArc(p,-7,-7,4,4,180,90);g.DrawLine(p,-5,-7,2,-7);g.DrawLine(p,2,-7,2,-6);break;
            case "retry":g.DrawArc(p,-6.5f,-6.5f,13,13,205,310);g.DrawLine(p,-6,-2,-6,-7);g.DrawLine(p,-6,-2,-1,-2);break;
            case "bin":g.DrawLine(p,-7,-5,7,-5);g.DrawLine(p,-2,-7.5f,2,-7.5f);
                g.DrawLines(p,new PointF[]{new PointF(-5.5f,-5),new PointF(-4.5f,7),new PointF(4.5f,7),new PointF(5.5f,-5)});break;
            case "wave":float[] bars={3,7.2f,4.4f,9,3.7f};p.Width=2.55f;
                for(int i=0;i<5;i++)g.DrawLine(p,(i-2)*4.35f,-bars[i]+1,(i-2)*4.35f,bars[i]-1);break;
            }
        }g.Restore(state);
    }
    [DllImport("user32")] static extern bool SetWindowDisplayAffinity(IntPtr h,uint mode);
    public static void Private(IntPtr h){SetWindowDisplayAffinity(h,0x11);}
}

// A layered window stays above the taskbar without taking focus from the destination.
internal sealed class Strip : Form {
    [DllImport("user32")] static extern bool UpdateLayeredWindow(IntPtr h,IntPtr dst,ref Point pos,ref Size size,IntPtr src,ref Point origin,int key,ref Blend blend,int flags);
    [DllImport("user32")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32")] static extern int ReleaseDC(IntPtr hwnd,IntPtr dc);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [StructLayout(LayoutKind.Sequential, Pack=1)] struct Blend {public byte op,flags,alpha,format;}
    protected override bool ShowWithoutActivation {get{return true;}}
    protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x08080080;return p;}}
    protected override void WndProc(ref Message m){if(m.Msg==0x21){m.Result=(IntPtr)3;return;} base.WndProc(ref m);}
    readonly Font text=PaintKit.Font(16,true), note=PaintKit.Font(14,true);
    readonly float[] bars=new float[6];
    long lastFrame;
    const int Pad=10, Pill=90, HeightBar=34, Cap=414;
    int width, height, down;
    float level;
    Rectangle working;
    readonly float zoom;
    bool compact,noteWarning;
    string previous,caption;
    int cw,ch;

    public Action Open;
    public bool Captions=true;
    public Strip() {
        using(var g=Graphics.FromHwnd(IntPtr.Zero))zoom=Math.Max(1f,g.DpiX/96f);
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;
        AutoScaleMode=AutoScaleMode.None;Text=Ui.App;
        MouseMove+=delegate(object o,MouseEventArgs e){Cursor=Hit(e.Location)>0?Cursors.Hand:Cursors.Default;};
        MouseDown+=delegate(object o,MouseEventArgs e){down=e.Button==MouseButtons.Left?Hit(e.Location):0;};
        MouseUp+=delegate(object o,MouseEventArgs e){
            int k=down;down=0;
            if(k==0||k!=Hit(e.Location)||e.Button!=MouseButtons.Left)return;
            if(k==3){Hide();Open();}
        };
    }
    public void ApplyTheme(){
        if(!Visible)return;
        if(compact)Note(caption,noteWarning);
        else if(active!=null)Live(active,"",true);
    }
    public new void Hide(){EndAnimation();base.Hide();previous=caption=null;down=0;}
    int Hit(Point pt){return compact?3:0;}
    public bool OverButton(){return Visible && Hit(PointToClient(Cursor.Position))>0;}
    protected override void Dispose(bool disposing) {if(disposing){EndAnimation();fg.Dispose();bg.Dispose();text.Dispose();note.Dispose();}base.Dispose(disposing);}
    public void AnchorHere(){working=Screen.FromHandle(GetForegroundWindow()).WorkingArea;Array.Clear(bars,0,bars.Length);previous=null;lastFrame=0;level=0;down=0;}
    static void Bubble(Graphics g,int x,int y,int w,int h,int radius){
        for(int i=7;i>0;i-=2) PaintKit.Box(g,Color.FromArgb(14,0,0,0),x-i,y+2-i,w+2*i,h+2*i,radius+i);
        PaintKit.Box(g,PaintKit.Overlay,x,y,w,h,radius);
        if(Theme.Light)using(var pen=new Pen(PaintKit.Edge))
            using(var path=PaintKit.Round(new RectangleF(x+.5f,y+.5f,w-1,h-1),radius-.5f))g.DrawPath(pen,path);
    }
    void Measure(string s){
        if(previous==s)return;
        previous=s;caption="";cw=ch=0;
        if(string.IsNullOrWhiteSpace(s))return;
        using(var probe=new Bitmap(1,1))using(var g=Graphics.FromImage(probe)){
            PaintKit.Setup(g,true);
            s=s.Replace('\n',' ').Replace('\r',' ').Trim();
            // Single-line tail for every state. Slice at grapheme boundaries, not UTF-16 halves.
            int max=Cap-30;
            if(s.Length>240){int start=s.Length-240;if(char.IsLowSurrogate(s[start]))start++;s="… "+s.Substring(start);}
            if(g.MeasureString(s,text).Width>max){
                int[] cuts=System.Globalization.StringInfo.ParseCombiningCharacters(s);
                int lo=1, hi=cuts.Length;
                while(lo<hi){int mid=(lo+hi)/2;
                    if(g.MeasureString("… "+s.Substring(cuts[mid]),text).Width>max)lo=mid+1;else hi=mid;
                }
                int at=lo<cuts.Length?cuts[lo]:s.Length;
                int space=s.IndexOf(' ',at);
                if(space>=at && space-at<12 && space+1<s.Length)at=space+1;
                s="… "+s.Substring(at);
            }
            caption=s;var line=g.MeasureString(s,text);
            cw=Math.Min(Cap,(int)Math.Ceiling(line.Width)+32);cw+=(cw%2);
            ch=HeightBar;
        }
    }
    Bitmap Canvas(int w,int h){width=w;height=h;return new Bitmap((int)Math.Ceiling(w*zoom),(int)Math.Ceiling(h*zoom),PixelFormat.Format32bppPArgb);}
    Bitmap surface;
    bool layerLight;
    Graphics canvas;
    IntPtr mem,hDib,prior;
    [DllImport("gdi32")]static extern IntPtr CreateDIBSection(IntPtr dc,ref BInfo info,uint u,out IntPtr bits,IntPtr section,uint offset);
    [StructLayout(LayoutKind.Sequential)]struct BInfo{public int size,w,h;public ushort planes,bits;public int compression,bytes,horiz,vert,used,important;}
    void ReleaseSurface(){
        if(canvas!=null)canvas.Dispose();canvas=null;
        if(surface!=null)surface.Dispose();surface=null;
        if(mem!=IntPtr.Zero){if(prior!=IntPtr.Zero)SelectObject(mem,prior);DeleteDC(mem);}mem=prior=IntPtr.Zero;
        if(hDib!=IntPtr.Zero)DeleteObject(hDib);hDib=IntPtr.Zero;
    }
    void BaseLayer(string words,string label){
        compact=false;
        string next=label.Length!=0?label:Captions?words:"";
        // Both the caption and its background are cached between animation frames.
        if(surface!=null&&previous==next&&layerLight==Theme.Light)return;
        layerLight=Theme.Light;
        Measure(next);int w=ch==0?Pill:Math.Max(Pill,32+cw),h=HeightBar;
        width=2*Pad+w;height=2*Pad+h;
        int px=(int)Math.Ceiling(width*zoom),py=(int)Math.Ceiling(height*zoom);
        if(surface==null||surface.Width!=px||surface.Height!=py){
            ReleaseSurface();mem=CreateCompatibleDC(IntPtr.Zero);IntPtr data;
            var info=new BInfo{size=40,w=px,h=-py,planes=1,bits=32};
            hDib=CreateDIBSection(mem,ref info,0,out data,IntPtr.Zero,0);
            if(hDib==IntPtr.Zero||mem==IntPtr.Zero||data==IntPtr.Zero){ReleaseSurface();throw new InvalidOperationException();}
            prior=SelectObject(mem,hDib);surface=new Bitmap(px,py,px*4,PixelFormat.Format32bppPArgb,data);
            canvas=Graphics.FromImage(surface);canvas.ScaleTransform(zoom,zoom);PaintKit.Setup(canvas,true);
        }
        bg.Color=PaintKit.Overlay;fg.Color=PaintKit.OverlayText;
        canvas.Clear(Color.Transparent);Bubble(canvas,Pad,Pad,w,h,Math.Min(18,h/2));
        if(ch!=0)using(var fmt=new StringFormat{LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap})
            canvas.DrawString(caption,text,fg,new RectangleF(Pad+47,Pad+.5f,w-59,h),fmt);
    }
    readonly SolidBrush bg=new SolidBrush(PaintKit.Overlay),fg=new SolidBrush(PaintKit.OverlayText);
    // A fixed, symmetric envelope. The middle reacts first, the shoulders follow.
    // Coefficients depend on actual frame time, not the display refresh rate.
    void Wave(bool busy,int rms){
        int x=ch==0?width/2:Pad+24,y=height/2,radius=ch==0?5:2;
        long now=System.Diagnostics.Stopwatch.GetTimestamp();
        double dt=lastFrame==0?.016:Math.Max(.002,Math.Min(.075,(now-lastFrame)/(double)System.Diagnostics.Stopwatch.Frequency));
        lastFrame=now;
        float input=busy?0:(float)Math.Min(1,Math.Log(1+Math.Max(0,rms-75)/240.0)/2.92);
        level+=(input-level)*(float)(1-Math.Exp(-dt/(input>level?.049:.14)));
        bars[0]=level;
        float follow=(float)(1-Math.Exp(-dt/.041));
        for(int i=1;i<bars.Length;i++)bars[i]+=(bars[i-1]-bars[i])*follow;
        var g=canvas;
        int half=ch==0?31:14;
        g.FillRectangle(bg,x-half,y-12,half*2,24);
        var state=g.Save();g.ResetTransform();
        int bw=Math.Max(3,(int)Math.Round(zoom*3));
        for(int i=-radius;i<=radius;i++){
            int k=Math.Abs(i);double u=k/(radius+.42);
            float taper=(float)(.12+.88*Math.Pow(Math.Cos(u*Math.PI*.5),1.35));
            float h=bw+17*zoom*taper*bars[k];
            float left=(float)Math.Round((x+i*(ch==0?5.4:5))*zoom-bw*.5f);
            float top=y*zoom-h*.5f;
            int gray=Theme.Light?(int)(32+64*u):(int)(175+72*(1-u*.78));
            fg.Color=Theme.Light?Color.FromArgb(gray,gray+10,gray+25):Color.FromArgb(gray,gray+2,gray+5);
            if(h-bw>.08f)g.FillRectangle(fg,left,top+bw*.5f,bw,h-bw);
            g.FillEllipse(fg,left,top,bw,bw);
            if(h-bw>.08f)g.FillEllipse(fg,left,top+h-bw,bw,bw);
        }
        g.Restore(state);g.Flush();
    }
    public Bitmap Render(string words,string label,string time,bool busy,bool backup,int peak,bool restart=false){
        BaseLayer(words,label);Wave(busy,peak);
        // A regular Clone can keep a reference to the shared DIB after resize.
        var copy=new Bitmap(surface.Width,surface.Height,PixelFormat.Format32bppPArgb);
        using(var g=Graphics.FromImage(copy)){g.CompositingMode=CompositingMode.SourceCopy;g.DrawImageUnscaled(surface,0,0);}
        return copy;
    }
    FrameClock clock;
    Take active;
    public int Frames{get;private set;}
    public void EndAnimation(){if(clock!=null)clock.Stop();clock=null;active=null;ReleaseSurface();previous=null;}
    public void Animate(Take take){
        if(active==take)return;
        EndAnimation();active=take;Frames=0;
        clock=new FrameClock(this,delegate{if(active==take)Live(take,"",true);});
        Live(take,"",true);clock.Start();
    }
    public void Live(Take take,string lang,bool safe){
        bool warning=take.SpeechError||take.DiskError||take.MicError;
        string label=take.DiskError?Ui.SaveFailed:take.MicError?Ui.NoMic:take.Rechecking?Ui.Checking:take.SpeechError?Ui.SavingAudio:
            take.Clock.Elapsed.TotalMinutes>=29?Ui.TimeLimit:"";
        BaseLayer(take.Text,label);Wave(take.Stopping,take.Meter);
        var origin=new Point();var size=surface.Size;
        var pos=new Point(working.Left+(working.Width-size.Width)/2,working.Bottom-size.Height-(int)(3*zoom));
        if(!Visible){Bounds=new Rectangle(pos,size);Show();PaintKit.Private(Handle);}
        var blend=new Blend{alpha=255,format=1};
        if(UpdateLayeredWindow(Handle,IntPtr.Zero,ref pos,ref size,mem,ref origin,0,ref blend,2))Frames++;
    }
    internal Bitmap RenderNote(string message,bool warn){
        int w;
        using(var p=new Bitmap(1,1))using(var g=Graphics.FromImage(p))w=Math.Min(420,(int)Math.Ceiling(g.MeasureString(message,note).Width)+67);
        var bmp=Canvas(w+Pad*2,HeightBar+Pad*2);
        try{
            using(var g=Graphics.FromImage(bmp)){
                g.ScaleTransform(zoom,zoom);PaintKit.Setup(g,true);Bubble(g,Pad,Pad,w,HeightBar,HeightBar/2);
                PaintKit.Glyph(g,warn?"wave":"check",Pad+19,Pad+HeightBar/2,PaintKit.OverlayText,.8f);
                PaintKit.String(g,message,note,PaintKit.OverlayText,Pad+32,Pad+1,w-57,HeightBar);
                PaintKit.Glyph(g,"more",Pad+w-16,Pad+HeightBar/2,PaintKit.OverlayHint,.88f);
            }
            return bmp;
        }catch{bmp.Dispose();throw;}
    }
    public void Note(string message,bool warn){
        EndAnimation();if(!Visible)AnchorHere();compact=true;down=0;caption=message;noteWarning=warn;
        using(var bmp=RenderNote(message,warn)) Present(bmp);
    }
    void Present(Bitmap bmp){
        var origin=new Point();var size=bmp.Size;
        var pos=new Point(working.Left+(working.Width-size.Width)/2,working.Bottom-size.Height-(int)(3*zoom));
        if(!Visible){Bounds=new Rectangle(pos,size);Show();PaintKit.Private(Handle);}
        var blend=new Blend{alpha=255,format=1};
        IntPtr dc=GetDC(IntPtr.Zero),mem=CreateCompatibleDC(dc),h=bmp.GetHbitmap(Color.FromArgb(0)),prev=SelectObject(mem,h);
        try{UpdateLayeredWindow(Handle,dc,ref pos,ref size,mem,ref origin,0,ref blend,2);}
        finally {SelectObject(mem,prev);DeleteObject(h);DeleteDC(mem);ReleaseDC(IntPtr.Zero,dc);}
    }
}
}
