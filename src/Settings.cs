// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Rech {
internal enum Option { Shortcut, Speech, Display, Appearance, Insert, Captions, Startup }

// Both the tray and the window read the same committed values. Opening either is read-only.
internal sealed class Preferences {
    readonly string root;
    static readonly string[] keys={"Caps Lock","F8","F9","Ctrl + F8","Ctrl + Space"};
    static readonly string[] speech={"ru","en","uk","auto"}, display={null,"ru","en"};
    const string FileName="settings.txt";
    public int Shortcut {get;private set;}
    public bool Light {get;private set;}
    public bool Insert {get;private set;}
    public bool Captions {get;private set;}
    public bool? AtLogin {get;private set;}
    public void RefreshLogin(Func<string,bool> read){
        try{AtLogin=read(root);}catch{AtLogin=null;}
    }
    public string Language {get;private set;}
    public Preferences(string folder){
        root=folder;
        Insert=!File.Exists(Path.Combine(root,"no-insert"));
        Captions=!File.Exists(Path.Combine(root,"no-captions"));
        Language="ru";
        try {
            var code=Read("language.txt").Trim();
            if(Array.IndexOf(speech,code)>=0)Language=code;
        }catch(IOException){}catch(UnauthorizedAccessException){}
        try {
            foreach(var line in Read(FileName).Split('\r','\n')){
                int key;
                if(line.StartsWith("shortcut=",StringComparison.Ordinal) && int.TryParse(line.Substring(9),out key) && key>=0 && key<keys.Length)Shortcut=key;
                if(line=="theme=light" || line=="theme=dark")Light=line=="theme=light";
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    string Read(string name){
        var file=new FileInfo(Path.Combine(root,name));
        try {
            if((File.GetAttributes(file.FullName)&FileAttributes.ReparsePoint)!=0 || file.Length>4096)throw new IOException();
            return File.ReadAllText(file.FullName);
        }catch(FileNotFoundException){return "";}
    }
    void Update(string prefix,string value){
        // Re-read before updating. Preserve unrelated lines, including comments and blank lines.
        string text=Read(FileName),entry=prefix+value;
        var separators=new[]{'\r','\n'};
        int start=0;bool found=false;
        while(start<text.Length){
            int end=text.IndexOfAny(separators,start);
            if(end<0)end=text.Length;
            if(text.IndexOf(prefix,start,end-start,StringComparison.Ordinal)==start){
                text=text.Remove(start,end-start).Insert(start,entry);
                end=start+entry.Length;found=true;
            }
            start=end+1;
        }
        if(!found){
            if(text.Length>0 && text[text.Length-1]!='\n' && text[text.Length-1]!='\r')text+="\r\n";
            text+=entry+"\r\n";
        }
        if(System.Text.Encoding.UTF8.GetByteCount(text)>4096)throw new IOException();
        Ui.WritePreference(Path.Combine(root,FileName),text);
    }
    public int Selected(Option option){
        switch(option){
            case Option.Shortcut:return Shortcut;
            case Option.Speech:return Array.IndexOf(speech,Language);
            case Option.Display:return Array.IndexOf(display,Ui.Preference);
            case Option.Appearance:return Light?1:0;
            case Option.Insert:return Insert?1:0;
            case Option.Captions:return Captions?1:0;
            case Option.Startup:return AtLogin==true?1:0;
            default:throw new ArgumentOutOfRangeException("option");
        }
    }
    public static string Label(Option option){
        switch(option){
            case Option.Shortcut:return Ui.HoldKey;
            case Option.Speech:return Ui.Recognition;
            case Option.Display:return Ui.Interface;
            case Option.Appearance:return Ui.Appearance;
            case Option.Insert:return Ui.AutoInsert;
            case Option.Captions:return Ui.Captions;
            case Option.Startup:return Ui.LoginLabel;
            default:throw new ArgumentOutOfRangeException("option");
        }
    }
    public static string[] Choices(Option option){
        switch(option){
            case Option.Shortcut:return keys;
            case Option.Speech:return Array.ConvertAll<string,string>(speech,Ui.SpeechLanguage);
            case Option.Display:return Array.ConvertAll<string,string>(display,Ui.InterfaceLanguage);
            case Option.Appearance:return new[]{Ui.Dark,Ui.Light};
            default:return null;
        }
    }
    public void Save(Option option,int index){
        var choices=Choices(option);
        if(index<0 || index>=(choices==null?2:choices.Length))throw new ArgumentOutOfRangeException("index");
        if(index==Selected(option))return;
        switch(option){
            case Option.Shortcut:
                Update("shortcut=",index.ToString(System.Globalization.CultureInfo.InvariantCulture));Shortcut=index;break;
            case Option.Appearance:
                Update("theme=",index==1?"light":"dark");Light=index==1;break;
            case Option.Speech:
                Ui.WritePreference(Path.Combine(root,"language.txt"),speech[index]);Language=speech[index];break;
            case Option.Display:Ui.Save(root,display[index]);break;
            case Option.Insert:
                Ui.WritePreference(Path.Combine(root,"no-insert"),index==1?null:"1");Insert=index==1;break;
            case Option.Startup:
                if(!AtLogin.HasValue)throw new InvalidOperationException();
                try{Login.Set(root,index==1);}finally{RefreshLogin(Login.Read);}
                if(AtLogin!=(index==1))throw new IOException();
                break;
            case Option.Captions:
                Ui.WritePreference(Path.Combine(root,"no-captions"),index==1?null:"1");Captions=index==1;break;
        }
    }
}

// Use the same palette for the tray, nested menus and setting pickers.
internal sealed class MenuColors : ProfessionalColorTable {
    public override Color ToolStripDropDownBackground {get{return PaintKit.Ink;}}
    public override Color ImageMarginGradientBegin {get{return PaintKit.Ink;}}
    public override Color ImageMarginGradientMiddle {get{return PaintKit.Ink;}}
    public override Color ImageMarginGradientEnd {get{return PaintKit.Ink;}}
    public override Color MenuBorder {get{return PaintKit.Edge;}}
    public override Color MenuItemSelected {get{return PaintKit.Tile;}}
    public override Color MenuItemBorder {get{return PaintKit.Tile;}}
    public override Color SeparatorDark {get{return PaintKit.Edge;}}
    public override Color SeparatorLight {get{return PaintKit.Ink;}}
    public override Color CheckBackground {get{return PaintKit.Tile;}}
    public override Color CheckSelectedBackground {get{return PaintKit.Tile;}}
}
internal sealed class MenuRenderer : ToolStripProfessionalRenderer {
    public MenuRenderer():base(new MenuColors()){RoundedEdges=false;}
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){
        e.TextColor=e.Item.Enabled?PaintKit.White:PaintKit.Quiet;base.OnRenderItemText(e);
    }
    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e){
        e.ArrowColor=PaintKit.White;base.OnRenderArrow(e);
    }
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e){
        var r=e.ImageRectangle;PaintKit.Setup(e.Graphics);
        PaintKit.Glyph(e.Graphics,"check",r.Left+r.Width/2,r.Top+r.Height/2,PaintKit.Accent,r.Height/16f);
    }
}

internal sealed class Settings : Form {
    [DllImport("user32")]static extern bool ReleaseCapture();
    [DllImport("user32")]static extern IntPtr SendMessage(IntPtr w,int msg,IntPtr wp,IntPtr lp);
    const int W=462,H=456,Column=236,Field=202;
    readonly Preferences prefs;
    readonly Action<Option,int> change;
    readonly float z;
    readonly Font heading,regular,button,small;
    readonly Picker hold,speech,display;
    readonly Flat dark,light,close;
    readonly Switch insert,captions,startup;
    bool busy;
    string error;
    int U(int n){return (int)Math.Round(z*n);}
    Rectangle Rect(int x,int y,int w,int h){return new Rectangle(U(x),U(y),U(w),U(h));}
    public Settings(Icon icon,Preferences preferences,Action<Option,int> changed){
        prefs=preferences;change=changed;
        SuspendLayout();DoubleBuffered=true;AutoScaleMode=AutoScaleMode.None;
        var area=Screen.FromPoint(Cursor.Position).WorkingArea;
        using(var g=Graphics.FromHwnd(IntPtr.Zero))z=Math.Max(.65f,Math.Min(g.DpiX/96f,Math.Min((area.Width-12f)/W,(area.Height-12f)/H)));
        heading=PaintKit.Font(U(22),true);regular=PaintKit.Font(U(15));button=PaintKit.Font(U(14),true);small=PaintKit.Font(U(13));
        Icon=icon;Font=regular;FormBorderStyle=FormBorderStyle.None;MaximizeBox=false;
        StartPosition=FormStartPosition.Manual;ClientSize=new Size(U(W),U(H));
        Location=new Point(area.Left+(area.Width-Width)/2,area.Top+(area.Height-Height)/2);
        using(var path=PaintKit.Round(new RectangleF(0,0,Width,Height),U(13)))Region=new Region(path);
        hold=AddPicker(Option.Shortcut,66);speech=AddPicker(Option.Speech,116);display=AddPicker(Option.Display,166);
        dark=AddTheme(0,Column);light=AddTheme(1,Column+104);
        insert=AddSwitch(Option.Insert,274);captions=AddSwitch(Option.Captions,320);
        startup=AddSwitch(Option.Startup,366);
        close=new Flat("","cross",delegate{Close();}){Bounds=Rect(W-50,14,32,32)};
        Controls.Add(close);
        MouseDown+=delegate(object sender,MouseEventArgs e){
            if(e.Button==MouseButtons.Left && e.Y<U(56)){ReleaseCapture();SendMessage(Handle,0xA1,(IntPtr)2,IntPtr.Zero);}
        };
        Sync();ResumeLayout(true);
    }
    Picker AddPicker(Option option,int y){
        var picker=new Picker(option,change){Bounds=Rect(Column,y,Field,36),Font=button};
        Controls.Add(picker);return picker;
    }
    Flat AddTheme(int index,int x){
        var b=new Flat("","",delegate{change(Option.Appearance,index);}){Bounds=Rect(x,216,98,36),Font=button};
        Controls.Add(b);return b;
    }
    Switch AddSwitch(Option option,int y){
        var b=new Switch{Bounds=Rect(14,y,W-28,42),AutoCheck=false};
        b.Click+=delegate{change(option,b.Checked?0:1);};Controls.Add(b);return b;
    }
    public void Sync(){
        error=null;Text=Ui.App+"  ·  "+Ui.SettingsTitle;close.AccessibleName=Ui.Close;
        BackColor=PaintKit.Ink;ForeColor=PaintKit.White;
        hold.Sync(prefs);speech.Sync(prefs);display.Sync(prefs);
        dark.Text=Ui.Dark;light.Text=Ui.Light;
        dark.Primary=!prefs.Light;light.Primary=prefs.Light;
        dark.Active=prefs.Light;light.Active=!prefs.Light;
        dark.AccessibleName=Ui.Appearance+": "+dark.Text;light.AccessibleName=Ui.Appearance+": "+light.Text;
        insert.Text=Ui.AutoInsert;insert.Checked=prefs.Insert;
        captions.Text=Ui.Captions;captions.Checked=prefs.Captions;
        startup.Text=prefs.AtLogin.HasValue?Ui.LoginLabel:Ui.LoginUnknown;
        startup.Checked=prefs.AtLogin==true;startup.Enabled=!busy && prefs.AtLogin.HasValue;
        Invalidate(true);
    }
    public void Warn(string message){error=message;Invalidate();}
    public void SetBusy(bool value){
        busy=value;
        foreach(Control c in Controls)if(c!=close)c.Enabled=!busy && (c!=startup || prefs.AtLogin.HasValue);
        Invalidate(true);
    }
    protected override bool ProcessCmdKey(ref Message m,Keys key){
        if(key==Keys.Escape){Close();return true;}
        return base.ProcessCmdKey(ref m,key);
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);var g=e.Graphics;PaintKit.Setup(g);
        using(var pen=new Pen(PaintKit.Border))using(var path=PaintKit.Round(new RectangleF(0,0,Width-1,Height-1),U(13)))g.DrawPath(pen,path);
        PaintKit.String(g,Ui.SettingsTitle,heading,PaintKit.White,U(22),U(11),U(350),U(38));
        var fg=busy?PaintKit.Quiet:PaintKit.White;
        PaintKit.String(g,Ui.HoldKey,regular,fg,U(22),hold.Top,U(210),hold.Height);
        PaintKit.String(g,Ui.Recognition,regular,fg,U(22),speech.Top,U(210),speech.Height);
        PaintKit.String(g,Ui.Interface,regular,fg,U(22),display.Top,U(210),display.Height);
        PaintKit.String(g,Ui.Appearance,regular,fg,U(22),dark.Top,U(210),dark.Height);
        using(var pen=new Pen(PaintKit.Edge))g.DrawLine(pen,U(24),U(265),U(W-24),U(265));
        PaintKit.String(g,busy?Ui.SettingsBusy:(error??Ui.SettingsHint),small,!busy && error!=null?PaintKit.Orange:PaintKit.Quiet,U(12),U(414),U(W-24),U(28),true);
    }
    protected override void Dispose(bool disposing){
        base.Dispose(disposing);
        if(disposing){heading.Dispose();regular.Dispose();button.Dispose();small.Dispose();}
    }

    // Native button and checkbox semantics keep Tab, Space and accessibility working.
    sealed class Picker : Button {
        readonly ContextMenuStrip list=new ContextMenuStrip{Renderer=new MenuRenderer()};
        readonly Option option;
        int current;
        public Picker(Option key,Action<Option,int> change){
            option=key;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Cursor=Cursors.Hand;DoubleBuffered=true;
            var labels=Preferences.Choices(key);
            for(int i=0;i<labels.Length;i++){
                int index=i;
                list.Items.Add(labels[i],null,delegate{change(key,index);});
            }
        }
        public void Sync(Preferences prefs){
            var labels=Preferences.Choices(option);current=prefs.Selected(option);
            Text=labels[current];AccessibleName=Preferences.Label(option)+": "+Text;
            for(int i=0;i<labels.Length;i++){
                var item=(ToolStripMenuItem)list.Items[i];item.Text=labels[i];item.Checked=i==current;
            }
        }
        protected override void OnClick(EventArgs e){
            base.OnClick(e);
            list.Font=Font;list.MinimumSize=new Size(Width,0);
            list.Show(this,new Point(0,Height+2));list.Items[current].Select();
        }
        protected override bool ProcessCmdKey(ref Message m,Keys key){
            if(key==Keys.Down || key==(Keys.Alt|Keys.Down) || key==Keys.F4){PerformClick();return true;}
            return base.ProcessCmdKey(ref m,key);
        }
        protected override void OnEnabledChanged(EventArgs e){
            if(!Enabled && list.Visible)list.Close();base.OnEnabledChanged(e);
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;PaintKit.Setup(g);g.Clear(Parent.BackColor);float s=Height/36f;
            bool hover=Enabled && ClientRectangle.Contains(PointToClient(Cursor.Position));
            PaintKit.Box(g,hover?PaintKit.Edge:PaintKit.Tile,0,0,Width,Height,8*s);
            PaintKit.String(g,Text,Font,Enabled?PaintKit.White:PaintKit.Quiet,11*s,0,Width-38*s,Height);
            float x=Width-17*s,y=Height/2f;
            using(var pen=new Pen(PaintKit.Quiet,1.6f*s)){
                g.DrawLine(pen,x-4*s,y-2*s,x,y+2*s);g.DrawLine(pen,x,y+2*s,x+4*s,y-2*s);
            }
            if(Focused && ShowFocusCues)FocusRing(g,ClientRectangle,s);
        }
        protected override void Dispose(bool disposing){if(disposing)list.Dispose();base.Dispose(disposing);}
    }
    sealed class Switch : CheckBox {
        public Switch(){FlatStyle=FlatStyle.Flat;Cursor=Cursors.Hand;DoubleBuffered=true;}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;PaintKit.Setup(g);g.Clear(Parent.BackColor);float s=Height/42f;
            if(Enabled && ClientRectangle.Contains(PointToClient(Cursor.Position)))PaintKit.Box(g,PaintKit.Tile,0,0,Width,Height,8*s);
            PaintKit.String(g,Text,Font,Enabled?PaintKit.White:PaintKit.Quiet,8*s,0,Width-70*s,Height);
            float x=Width-50*s;
            PaintKit.Box(g,Checked?(Enabled?PaintKit.Accent:PaintKit.Quiet):PaintKit.Border,x,10*s,40*s,22*s,11*s);
            using(var brush=new SolidBrush(Checked?PaintKit.Ink:PaintKit.White))g.FillEllipse(brush,x+(Checked?21:3)*s,13*s,16*s,16*s);
            if(Focused && ShowFocusCues)FocusRing(g,ClientRectangle,s);
        }
    }
    static void FocusRing(Graphics g,Rectangle bounds,float s){
        using(var p=new Pen(PaintKit.Accent,s))using(var path=PaintKit.Round(new RectangleF(1,1,bounds.Width-3,bounds.Height-3),8*s))g.DrawPath(p,path);
    }
}
}
