// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Windows.Forms;
using System.IO;

namespace Rech {
internal sealed class Flat : Button {
    public bool Active,Primary;
    bool over;
    readonly string glyph;
    public Flat(string label,string icon,EventHandler click){
        glyph=icon;Text=label;Click+=click;Cursor=Cursors.Hand;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
        SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer,true);
    }
    protected override void OnMouseEnter(EventArgs e){over=true;base.OnMouseEnter(e);Invalidate();}
    protected override void OnMouseLeave(EventArgs e){over=false;base.OnMouseLeave(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.Clear(BackColor);PaintKit.Setup(g);float s=Height/32f;
        var fg=!Enabled?PaintKit.Disabled:Primary?PaintKit.Ink:Active?PaintKit.Accent:over||Text!=""?PaintKit.White:PaintKit.Quiet;
        var bg=glyph=="retry"?PaintKit.Tile:BackColor;
        if(Enabled&&Primary)bg=over?PaintKit.PrimaryHover:PaintKit.Accent;
        else if(Active)bg=PaintKit.Selected;
        else if(Enabled&&over)bg=bg==PaintKit.Tile?PaintKit.Edge:PaintKit.Tile;
        if(Enabled&&over&&glyph=="bin")fg=PaintKit.Orange;
        PaintKit.Box(g,bg,.5f,.5f,Width-1,Height-1,Height*.25f);
        if(glyph!="")PaintKit.Glyph(g,glyph,Text==""?Width/2f:20*s,Height/2f,fg,s*.95f);
        if(Text!=""){float off=glyph==""?0:19*s;PaintKit.String(g,Text,Font,fg,off,-.5f,Width-off,Height,true);}
        if(Focused&&ShowFocusCues)using(var pen=new Pen(Primary?PaintKit.Ink:PaintKit.White))using(var path=PaintKit.Round(new RectangleF(1,1,Width-3,Height-3),Height*.4f))g.DrawPath(pen,path);
    }
}
internal sealed class History:Form {
    [DllImport("user32")]static extern bool ReleaseCapture();
    [DllImport("user32")]static extern IntPtr SendMessage(IntPtr w,int msg,IntPtr wp,IntPtr lp);
    [DllImport("uxtheme",CharSet=CharSet.Unicode)]static extern int SetWindowTheme(IntPtr h,string name,string ids);
    readonly Vault vault;
    readonly TextBox find=new TextBox(),body=new TextBox();
    readonly Timer reset=new Timer{Interval=1850};
    readonly Flat all,drafts,search,settings,back,copy,remove,retry,clear,minimize,close;
    readonly List<Entry> rows=new List<Entry>();
    readonly ToolTip help=new ToolTip{InitialDelay=450,ReshowDelay=100,OwnerDraw=true};
    readonly Font heading,regular,meta,small,button;
    readonly float z;
    const int W=454,H=484,TopY=110,Row=88,Page=4;
    int scroll,index,hover=-1,press=-1;
    bool isDrafts,busy,details,searching,warn,copyHover,keyboard;
    string message="",activity="";
    public bool Confirming {get;private set;}
    public Action<Entry> OnRetry;
    public Action OnSettings;
    public Func<bool> Busy;
    public string Id{get{return Current==null?null:Current.Id;}}
    Entry Current{get{return index<0||index>=rows.Count?null:rows[index];}}
    int U(int i){return (int)Math.Round(i*z);}
    Rectangle Rect(int x,int y,int w,int h){return new Rectangle(U(x),U(y),U(w),U(h));}
    Font Face(int size,bool bold=false){return PaintKit.Font(U(size),bold);}
    Flat Btn(int x,int y,int w,int h,string icon,EventHandler click){
        var b=new Flat("",icon,click){Font=button,Bounds=Rect(x,y,w,h)};Controls.Add(b);return b;
    }
    void LabelButton(Flat button,string hint,string text=""){
        button.Text=text;button.AccessibleName=hint;help.SetToolTip(button,hint);
    }
    void ThemeBody(){
        if(body.IsHandleCreated)SetWindowTheme(body.Handle,Theme.Light?"Explorer":"DarkMode_Explorer",null);
    }
    public void ApplyTheme(){
        BackColor=body.BackColor=PaintKit.Ink;
        ForeColor=find.ForeColor=body.ForeColor=PaintKit.White;
        find.BackColor=clear.BackColor=PaintKit.Tile;
        help.BackColor=PaintKit.Overlay;help.ForeColor=PaintKit.OverlayText;
        ThemeBody();Invalidate(true);
    }
    public void Translate(){
        Text=Ui.HistoryWindow;find.AccessibleName=Ui.SearchHint;body.AccessibleName=Ui.BodyHint;
        LabelButton(all,Ui.AllHint,Ui.All);LabelButton(drafts,Ui.DraftsHint,Ui.Drafts);
        LabelButton(settings,Ui.Russian?"Настройки":"Settings");
        LabelButton(search,Ui.Search);LabelButton(minimize,Ui.Minimize);LabelButton(close,Ui.Close);
        LabelButton(back,Ui.Back);LabelButton(clear,Ui.CloseSearch);LabelButton(remove,Ui.DeleteHint);
        LabelButton(copy,Ui.CopyHint,Ui.Copy);LabelButton(retry,Ui.RetryHint,Ui.Retry);
        reset.Stop();message="";warn=false;Bind();
    }
    public History(Vault v,Icon icon){
        vault=v;SuspendLayout();DoubleBuffered=true;AutoScaleMode=AutoScaleMode.None;
        using(var g=Graphics.FromHwnd(IntPtr.Zero))z=Math.Max(.85f,Math.Min(g.DpiX/96,Math.Min((Screen.FromPoint(Cursor.Position).WorkingArea.Height-20f)/H,(Screen.FromPoint(Cursor.Position).WorkingArea.Width-20f)/W)));
        regular=Face(15);heading=Face(22,true);meta=Face(13);small=Face(13,true);button=Face(14,true);
        Icon=icon;Font=regular;
        KeyPreview=true;StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.None;
        ClientSize=new Size(U(W),U(H));MaximizeBox=false;
        using(var path=PaintKit.Round(new RectangleF(0,0,Width,Height),U(13)))Region=new Region(path);
        all=Btn(21,62,60,32,"",delegate{Filter(false);});
        drafts=Btn(87,62,110,32,"",delegate{Filter(true);});
        search=Btn(284,14,32,32,"search",delegate{Search(!searching);});
        settings=Btn(321,14,32,32,"settings",delegate{if(OnSettings!=null)OnSettings();});
        settings.Enter+=delegate{if(keyboard){keyboard=false;Invalidate();}};
        minimize=Btn(367,14,32,32,"min",delegate{WindowState=FormWindowState.Minimized;});
        close=Btn(404,14,32,32,"cross",delegate{Close();});
        back=Btn(14,14,32,32,"back",delegate{Detail(false);});
        clear=Btn(395,63,30,30,"cross",delegate{Search(false);});
        copy=Btn(287,421,145,38,"copy",delegate{CopyBody(false);});copy.Primary=true;
        remove=Btn(15,421,38,38,"bin",delegate{Remove();});
        retry=Btn(85,421,191,38,"retry",delegate{if(Current!=null&&!IsBusy())OnRetry(Current);});
        find.BorderStyle=BorderStyle.None;find.Bounds=Rect(54,67,334,23);Controls.Add(find);
        find.TextChanged+=delegate{Reload(null);};
        body.Font=Face(16);body.Multiline=true;body.ReadOnly=true;body.BorderStyle=BorderStyle.None;
        body.Bounds=Rect(24,105,406,251);body.HideSelection=false;Controls.Add(body);
        body.HandleCreated+=delegate{ThemeBody();};
        help.Draw+=delegate(object sender,DrawToolTipEventArgs e){
            e.DrawBackground();
            using(var pen=new Pen(PaintKit.Border))e.Graphics.DrawRectangle(pen,0,0,e.Bounds.Width-1,e.Bounds.Height-1);
            TextRenderer.DrawText(e.Graphics,e.ToolTipText,e.Font,e.Bounds,PaintKit.OverlayText,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
        };
        ApplyTheme();
        reset.Tick+=delegate{message="";reset.Stop();Invalidate();};
        MouseWheel+=delegate(object o,MouseEventArgs e){if(!details){hover=-1;MoveList(scroll-Math.Sign(e.Delta)*Math.Max(1,Math.Abs(e.Delta)/120));}};
        MouseMove+=delegate(object o,MouseEventArgs e){int i=Hit(e);bool c=CopyHit(i,e);
            Cursor=i<0?Cursors.Default:Cursors.Hand;
            if(i!=hover||c!=copyHover){hover=i;copyHover=c;Invalidate();}};
        MouseLeave+=delegate{hover=-1;Invalidate();};
        MouseDown+=delegate(object o,MouseEventArgs e){if(e.Button!=MouseButtons.Left)return;
            if(e.Y<U(56)){ReleaseCapture();SendMessage(Handle,0xA1,(IntPtr)2,IntPtr.Zero);return;}press=Hit(e);};
        MouseUp+=delegate(object o,MouseEventArgs e){int i=Hit(e);if(e.Button!=MouseButtons.Left||i<0||i!=press)return;
            press=-1;index=i;keyboard=false;if(CopyHit(i,e))CopyBody(false);else Detail(true);};
        FormClosed+=delegate{reset.Stop();};ResumeLayout(true);Translate();
    }
    protected override void Dispose(bool disposing){if(disposing){reset.Dispose();help.Dispose();heading.Dispose();regular.Dispose();meta.Dispose();small.Dispose();button.Dispose();if(body.Font!=null)body.Font.Dispose();}base.Dispose(disposing);}
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);PaintKit.Private(Handle);}
    protected override bool ProcessCmdKey(ref Message m, Keys key){
        if(key==Keys.Escape){if(details)Detail(false);else if(searching)Search(false);else Close();return true;}
        if(key==(Keys.Control|Keys.F)){Search(true);return true;}
        if(key==(Keys.Control|Keys.C)&&!find.Focused){CopyBody(details&&body.SelectionLength>0);return true;}
        if(key==(Keys.Control|Keys.A)&&body.Focused){body.SelectAll();return true;}
        if(!details&&rows.Count>0){
            if(key==Keys.Enter&&(keyboard||find.Focused||ActiveControl==null)){Detail(true);return true;}
            if(key==Keys.Up||key==Keys.Down||key==Keys.PageUp||key==Keys.PageDown){
                index=Math.Min(rows.Count-1,Math.Max(0,index+(key==Keys.Up?-1:key==Keys.Down?1:key==Keys.PageUp?-Page:Page)));
                keyboard=true;MoveList(Math.Max(index-Page+1,Math.Min(index,scroll)));return true;}
        }
        return base.ProcessCmdKey(ref m,key);
    }
    int Hit(MouseEventArgs e){if(details||e.X<U(12)||e.X>=U(W-12)||e.Y<U(TopY)||e.Y>=U(TopY+Page*Row))return -1;int i=scroll+(int)((e.Y/z-TopY)/Row);return i>=rows.Count?-1:i;}
    bool CopyHit(int i,MouseEventArgs e){return i>=0&&e.X>=U(390)&&!String.IsNullOrWhiteSpace(rows[i].Text);}
    bool IsBusy(){return busy||(Busy!=null&&Busy());}
    void MoveList(int start){scroll=Math.Min(Math.Max(0,rows.Count-Page),Math.Max(0,start));if(!keyboard&&rows.Count>0&&(index<scroll||index>=scroll+Page))index=scroll;Invalidate();}
    void Filter(bool draft){isDrafts=draft;Reload(null);}
    void Search(bool on){details=false;searching=on;if(!on)find.Clear();Bind();if(on){find.Focus();find.SelectAll();}else ActiveControl=null;}
    internal void Detail(bool show){details=show&&Current!=null;hover=-1;message="";Bind();ActiveControl=null;if(!details&&searching)find.Focus();}
    public static bool Draft(Entry r){return r.Status!="done"&&r.Status!="saved";}
    static string Status(Entry r){switch(r.Status){case "recording":return Ui.Recording;case "interrupted":return Ui.Interrupted;case "failed":return r.Text.Length>0?Ui.Incomplete:Ui.Empty;case "cancelled":return Ui.Draft;case "saved":return Ui.Retried;default:return "";}}
    static string Duration(Entry r){return r.Seconds>0?TimeSpan.FromSeconds(Math.Max(1,Math.Round(r.Seconds))).ToString(@"mm\:ss"):"";}
    void Draw(Graphics g,string value,Font face,Color color,int x,int y,int w,int h,bool center=false){PaintKit.String(g,value,face,color,U(x),U(y),U(w),U(h),center);}
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);var g=e.Graphics;PaintKit.Setup(g);
        using(var p=new Pen(PaintKit.Border,1.2f))using(var path=PaintKit.Round(new RectangleF(0,0,Width-1,Height-1),U(13)))g.DrawPath(p,path);
        var item=Current;string info=message.Length>0?message:activity;
        if(details&&item!=null){
            Draw(g,Ui.When(item.Time),heading,PaintKit.White,55,11,258,38);
            string metaLine=Status(item);string duration=Duration(item);if(duration!="")metaLine+=(metaLine==""?"":"    ·    ")+duration;
            if(metaLine!="")Draw(g,metaLine,meta,Draft(item)?PaintKit.Orange:PaintKit.Quiet,24,55,400,24);
            if(info==""&&item.HasAudio)info=Ui.AudioUntil(item.Time.AddHours(72));
            Draw(g,info,meta,message.Length==0?PaintKit.Quiet:warn?PaintKit.Orange:PaintKit.Accent,23,368,408,30);
            using(var pen=new Pen(PaintKit.Edge))g.DrawLine(pen,U(23),U(86),U(431),U(86));return;
        }

        Draw(g,Ui.HistoryTitle,heading,PaintKit.White,21,11,245,38);
        if(searching){PaintKit.Box(g,PaintKit.Tile,U(20),U(60),U(412),U(36),U(15));PaintKit.Glyph(g,"search",U(38),U(78),PaintKit.Quiet,z*.85f);}
        if(rows.Count==0){
            string hint=searching&&find.TextLength>0?Ui.NotFound:isDrafts?Ui.NoDrafts:Ui.NoHistory;
            PaintKit.Glyph(g,"wave",U(W/2),U(220),PaintKit.Accent,1.65f*z);
            Draw(g,hint,regular,PaintKit.White,0,244,W,32,true);
        }
        for(int i=scroll;i<Math.Min(scroll+Page,rows.Count);i++){
            var r=rows[i];int y=TopY+(i-scroll)*Row;bool hilite=i==hover||keyboard&&i==index;
            if(hilite)PaintKit.Box(g,PaintKit.Tile,U(12),U(y+1),U(430),U(Row-2),U(13));
            if(i>scroll&&!hilite&&i-1!=hover&&!(keyboard&&index==i-1))using(var pen=new Pen(PaintKit.Edge))g.DrawLine(pen,U(24),U(y),U(430),U(y));
            var when=Ui.When(r.Time);string d=Duration(r);if(d!="")when+="    ·    "+d;
            Draw(g,when,meta,PaintKit.Quiet,23,y+9,208,21);
            string status=Status(r);if(status!="")Draw(g,status,small,Draft(r)?PaintKit.Orange:PaintKit.Accent,211,y+9,174,21);
            bool text=!String.IsNullOrWhiteSpace(r.Text);string line=text?r.Text:r.HasAudio?Ui.Transcribe:Ui.Missing;
            if(line.Length>180)line=line.Substring(0,180)+"…";
            using(var b=new SolidBrush(text?PaintKit.White:PaintKit.Accent))using(var fmt=new StringFormat{Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.LineLimit})
                g.DrawString(line.Replace('\n',' ').Replace('\r',' '),regular,b,Rect(23,y+33,357,47),fmt);
            if(hover==i&&copyHover)PaintKit.Box(g,PaintKit.Edge,U(391),U(y+27),U(36),U(36),U(18));
            PaintKit.Glyph(g,text?"copy":"more",U(409),U(y+45),hilite?PaintKit.Accent:PaintKit.Quiet,z);
        }
        if(rows.Count>Page){int len=Math.Max(22,Page*Row*Page/rows.Count);PaintKit.Box(g,Theme.Light?PaintKit.Disabled:PaintKit.Edge,U(W-8),U(TopY+(Page*Row-len)*scroll/(rows.Count-Page)),U(3),U(len),U(1));}
        if(info!=""){
            int tw=Math.Min(W-24,(int)(g.MeasureString(info,small).Width/z)+30);
            PaintKit.Box(g,PaintKit.Edge,U((W-tw)/2),U(H-50),U(tw),U(35),U(17));
            Draw(g,info,small,warn?PaintKit.Orange:PaintKit.Accent,8,H-51,W-16,35,true);
        }
    }
    public void Reload(string id){
        string q=find.Text.Trim();int pos=-1;rows.Clear();
        foreach(var r in vault.List()){
            if(isDrafts&&!Draft(r)||q!=""&&r.Text.IndexOf(q,StringComparison.CurrentCultureIgnoreCase)<0)continue;
            if(id==r.Id)pos=rows.Count;rows.Add(r);
        }
        if(pos<0){details=false;index=0;scroll=0;}else index=pos;
        keyboard=false;hover=-1;MoveList(Math.Max(index-Page+1,Math.Min(index,scroll)));Bind();
    }
    public void FocusId(string id){isDrafts=false;searching=false;find.Clear();Reload(id);}
    public void OpenResult(string id){FocusId(id);Detail(true);}
    void Bind(){
        var r=Current;bool v=details&&r!=null;
        settings.Enabled=!busy;
        back.Visible=copy.Visible=body.Visible=remove.Visible=v;retry.Visible=v&&r.HasAudio;
        all.Visible=drafts.Visible=!v&&!searching;search.Visible=!v;clear.Visible=find.Visible=!v&&searching;
        all.Active=!isDrafts;drafts.Active=isDrafts;all.Invalidate();drafts.Invalidate();
        if(v){
            bool has=!String.IsNullOrWhiteSpace(r.Text);copy.Enabled=has;retry.Enabled=remove.Enabled=!busy&&r.Status!="recording";
            string content=has?r.Text:r.HasAudio?Ui.TryAgain:Ui.NoAudio;
            if(body.Text!=content){body.Text=content;body.Select(0,0);body.ScrollToCaret();}
            using(var g=body.CreateGraphics())body.ScrollBars=g.MeasureString(content,body.Font,body.Width).Height>body.Height?ScrollBars.Vertical:ScrollBars.None;
        }else body.Clear();Invalidate();
    }
    public void SetBusy(bool value,string label){busy=value;activity=label;reset.Stop();message="";warn=false;Bind();}
    public void Tell(string s,bool warning){reset.Stop();message=s;warn=warning;reset.Start();Invalidate();}
    void CopyBody(bool selection){
        var r=Current;if(r==null||String.IsNullOrWhiteSpace(r.Text))return;
        try{
            var data=new DataObject();data.SetText(selection?body.SelectedText:r.Text,TextDataFormat.UnicodeText);
            foreach(var name in new[]{"CanIncludeInClipboardHistory","CanUploadToCloudClipboard","ExcludeClipboardContentFromMonitorProcessing"})data.SetData(name,false,new MemoryStream(new byte[4]));
            Clipboard.SetDataObject(data,true,4,50);Tell(selection?Ui.SelectionCopied:Ui.Copied,false);
        }catch{Tell(Ui.ClipboardBusy,true);}
    }
    void Remove(){
        var r=Current;if(r==null||IsBusy())return;
        using(var prompt=new Form{Text=Ui.DeleteTitle,BackColor=PaintKit.Ink,ForeColor=PaintKit.White,FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(U(360),U(142))}){
            prompt.Paint+=delegate(object sender,PaintEventArgs e){
                using(var pen=new Pen(PaintKit.Border))e.Graphics.DrawRectangle(pen,0,0,prompt.ClientSize.Width-1,prompt.ClientSize.Height-1);
            };
            prompt.Controls.Add(new Label{Bounds=Rect(21,19,320,58),ForeColor=PaintKit.White,Font=regular,Text=Ui.DeletePrompt});
            var no=new Flat(Ui.Cancel,"",delegate{prompt.DialogResult=DialogResult.Cancel;}){Bounds=Rect(108,85,104,38),Font=button,Active=true};
            prompt.Controls.Add(no);prompt.CancelButton=no;prompt.AcceptButton=no;
            prompt.Controls.Add(new Flat(Ui.Delete,"",delegate{prompt.DialogResult=DialogResult.Yes;}){Bounds=Rect(221,85,118,38),Font=button,Primary=true});
            Confirming=true;
            try{if(prompt.ShowDialog(this)!=DialogResult.Yes)return;}finally{Confirming=false;}
        }
        try{if(!IsBusy()){vault.Delete(r.Id);Reload(null);}}catch{Tell(Ui.DeleteError,true);}
    }
}
}
