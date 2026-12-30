// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 chyThor and ThorShare contributors
using System;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Diagnostics;

partial class Desk {
    const int W=360,H=288;
    float scale=1;
    string hover="";
    TextBox editor=new TextBox{BorderStyle=BorderStyle.None,MaxLength=24,Visible=false,BackColor=Color.White};
    ToolTip tip=new ToolTip();
    readonly List<Tuple<string,RectangleF>> hits=new List<Tuple<string,RectangleF>>();

    static Color C(int c)=>Color.FromArgb(255,Color.FromArgb(c));
    static GraphicsPath Round(float x,float y,float w,float h,float r){
        var p=new GraphicsPath();float d=Math.Min(Math.Min(w,h),2*r);
        p.AddArc(x,y,d,d,180,90);p.AddArc(x+w-d,y,d,d,270,90);p.AddArc(x+w-d,y+h-d,d,d,0,90);p.AddArc(x,y+h-d,d,d,90,90);p.CloseFigure();return p;
    }
    static void Fill(Graphics g,Color c,float x,float y,float w,float h,float r=11){
        using(var b=new SolidBrush(c))using(var p=Round(x,y,w,h,r))g.FillPath(b,p);
    }
    static void Label(Graphics g,string text,float x,float y,float w,float size,Color color,bool bold=false,bool center=false,float h=26){
        using(var f=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
        using(var b=new SolidBrush(color))
        using(var format=new StringFormat{Alignment=center?StringAlignment.Center:StringAlignment.Near,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter})
            g.DrawString(text,f,b,new RectangleF(x,y,w,h),format);
    }
    void ConnectionLabel(Graphics g){
        if(!Listening){
            Label(g,wanted?"等待局域网连接":"打开后所有人可见 10 分钟",85,96,159,12,Sub);
            return;
        }
        // Keep the active networks visible even with a long, user-chosen name.
        using(var font=new Font("Microsoft YaHei UI",12,GraphicsUnit.Pixel)){
            const float available=159;
            string suffix="·  "+linkLabel;
            float reserved=(float)Math.Ceiling(g.MeasureString(suffix,font).Width)+2;
            float wantedWidth=(float)Math.Ceiling(g.MeasureString(device,font).Width)+2;
            float width=Math.Min(available-reserved,wantedWidth);
            if(width<wantedWidth && width<48){Label(g,linkLabel,85,96,available,12,Sub);return;}
            Label(g,device,85,96,width,12,Sub);
            Label(g,suffix,85+width,96,available-width,12,Sub);
        }
    }
    static void Glyph(Graphics g,string id,float x,float y,float size,Color color){
        if(id=="share"){ShareMark.Draw(g,x,y,size,color);return;}
        var state=g.Save();g.TranslateTransform(x,y);g.ScaleTransform(size/24,size/24);
        using(var pen=new Pen(color,1.8f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}){
            void L(params int[] xy){var pts=new Point[xy.Length/2];for(int i=0;i<pts.Length;i++)pts[i]=new Point(xy[i*2],xy[i*2+1]);g.DrawLines(pen,pts);}
            switch(id){
                case "folder":L(3,8,3,5,9,5,11,8,20,8,21,9,21,18,20,19,4,19,3,18,3,8,11,8);break;
                case "settings":
                    g.DrawEllipse(pen,8.8f,8.8f,6.4f,6.4f);
                    var pts=new PointF[32];
                    for(int k=0;k<32;k++){double t=(k+.5)*Math.PI/16,r=k%4==0||k%4==3?10:8;pts[k]=new PointF((float)(12+r*Math.Cos(t)),(float)(12+r*Math.Sin(t)));}
                    g.DrawPolygon(pen,pts);break;
                case "close":L(6,6,18,18);L(18,6,6,18);break;
                case "prev":case "pickback":case "back":L(14,5,7,12,14,19);break;
                case "next":case "arrow":L(10,6,16,12,10,18);break;
                case "exit":g.DrawArc(pen,3,3,18,18,-54,288);L(12,2,12,11);break;
                case "ok":L(4,12,10,18,20,6);break;
                case "phone":using(var q=Round(5,1,14,22,3))g.DrawPath(pen,q);L(10,19,14,19);break;
                case "file":L(5,2,14,2,19,7,19,22,5,22,5,2);L(14,2,14,7,19,7);L(9,12,15,12);L(9,16,14,16);break;
                case "tablet":using(var q=Round(1,5,22,14,3))g.DrawPath(pen,q);L(17,11,17,13);break;
                case "send":L(12,15,12,3);L(7,8,12,3,17,8);L(4,14,4,19,6,21,18,21,20,19,20,14);break;
                case "wifi":g.DrawArc(pen,0,5,24,24,218,104);g.DrawArc(pen,4,10,16,16,220,100);g.DrawArc(pen,8,15,8,8,224,92);g.DrawEllipse(pen,11.4f,19,1.2f,1.2f);break;
            }
        }g.Restore(state);
    }
    public Desk(){
        FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;ShowInTaskbar=false;
        AutoScaleMode=AutoScaleMode.None;TopMost=true;DoubleBuffered=true;KeyPreview=true;Text="Thor · 华为分享";
        Controls.Add(editor);Theme(IsNight());
        Deactivate+=(s,e)=>{if(!choosing&&(screen=="home"||screen=="settings"||screen=="visibility"))Dismiss();};
        MouseLeave+=(s,e)=>{hover="";Invalidate();};
        KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape){Dismiss();e.Handled=true;}else if(e.KeyCode==Keys.Enter&&screen=="settings"){Act("save");e.SuppressKeyPress=true;}};
        FormClosing+=(s,e)=>{if(e.CloseReason==CloseReason.UserClosing&&!exiting){e.Cancel=true;Dismiss();}};
        DpiChanged+=(s,e)=>{if(Visible)BeginInvoke((Action)(()=>Place(Screen.FromHandle(Handle))));};
    }
    protected override CreateParams CreateParams{get{var c=base.CreateParams;c.ClassStyle|=0x20000;c.ExStyle|=0x80;return c;}}
    [DllImport("shcore.dll")]static extern int GetDpiForMonitor(IntPtr m,int kind,out uint x,out uint y);
    [DllImport("user32")]static extern IntPtr MonitorFromPoint(Point p,int flags);
    static Rectangle Fit(Rectangle area,float k){
        int d=(int)(12*k),w=(int)Math.Round(W*k),h=(int)Math.Round(H*k);
        return new Rectangle(area.Right-d-w,area.Bottom-d-h,w,h);
    }
    void Place(Screen monitor){
        var a=monitor.WorkingArea;
        var m=MonitorFromPoint(new Point(a.Left+a.Width/2,a.Top+a.Height/2),2);
        uint dx,dy;if(GetDpiForMonitor(m,0,out dx,out dy)!=0)dx=96;
        scale=Math.Min(dx/96f,Math.Min((float)a.Width/(W+24),(float)a.Height/(H+24)));
        Bounds=Fit(a,scale);
        using(var path=Round(0,0,Width,Height,17*scale)){var old=Region;Region=new Region(path);old?.Dispose();}
        editor.Bounds=new Rectangle((int)(32*scale),(int)(88*scale),(int)(294*scale),(int)(26*scale));
        if(Math.Abs(editor.Font.Size-15*scale)>.01){var prior=editor.Font;editor.Font=new Font("Microsoft YaHei UI",15*scale,GraphicsUnit.Pixel);if(prior!=Font&&prior.Name=="Microsoft YaHei UI"&&prior.Unit==GraphicsUnit.Pixel)prior.Dispose();}
    }
    void OpenPanel(bool notice){
        if(quiet){Invalidate();return;}
        if(exiting)return;
        if(screen!="settings")editor.Visible=false;
        Theme(IsNight());Place(Screen.FromPoint(Cursor.Position));hover="";hits.Clear();
        if(!Visible)Show();
        if(!notice){SetForegroundWindow(Handle);Activate();}
        Invalidate();
    }
    protected override bool ShowWithoutActivation=>screen=="ask"||screen=="success"||screen=="progress"||screen=="note"||Transmitting||screen=="sent";
    void Hit(string key,float x,float y,float w,float h){hits.Add(Tuple.Create(key,new RectangleF(x,y,w,h)));}
    string At(Point p)=>hits.LastOrDefault(h=>h.Item2.Contains(p.X/scale,p.Y/scale))?.Item1??"";
    protected override void OnMouseMove(MouseEventArgs e){
        base.OnMouseMove(e);string key=At(e.Location);
        if(key==hover)return;hover=key;Cursor=key==""?Cursors.Default:Cursors.Hand;
        tip.SetToolTip(this,key=="visibility"?(Listening?device+" · "+linkLabel+"\n选择可见范围":"选择可见范围"):key=="folder"?Folder:key=="settings"?"设置":key=="close"?"收起":key=="exit"?"关闭接收并退出":"");Invalidate();
    }
    string down;
    protected override void OnMouseDown(MouseEventArgs e){if(e.Button==MouseButtons.Left)down=At(e.Location);base.OnMouseDown(e);}
    protected override void OnMouseUp(MouseEventArgs e){
        base.OnMouseUp(e);var k=At(e.Location);
        if(k==down&&e.Button==MouseButtons.Left)Act(k);down=null;
    }
    void Act(string key){
        close.Stop();
        if(VisibilityAction(key)||SenderAction(key)){hover="";hits.Clear();Invalidate();return;}
        switch(key){

            case "exit":Exit();break;
            case "close":Dismiss();break;
            case "folder":OpenFolder();break;
            case "choose":Choose();break;
            case "settings":screen="settings";editor.Text=device;editor.Visible=true;editor.Focus();editor.SelectAll();break;
            case "back":screen="home";editor.Visible=false;break;
            case "startup":ToggleStartup();break;
            case "save":
                string n=Clean(editor.Text);if(string.IsNullOrEmpty(n)){editor.Focus();return;}
                Persist(NameFile,n);editor.Visible=false;screen="home";
                if(n!=device){device=n;if(wanted){Drop("");Start();}}break;
            case "yes":Answer(true);break;
            case "no":Answer(false);break;
            case "cancel":Send(new {@do="cancel",id=job});job="";Note("已取消接收");break;
            case "stop":Stop("");break;
        }
        hover="";hits.Clear();Invalidate();
    }
    void IconButton(Graphics g,string id,int x,int y){
        if(hover==id)Fill(g,Muted,x,y,34,34,17);
        Glyph(g,id,x+7,y+7,20,Ink);Hit(id,x,y,34,34);
    }
    void Button(Graphics g,string id,string text,int x,int y,int w,bool main){
        Fill(g,main?(hover==id?C(0x0C4BDD):Primary):(hover==id?Mist:Muted),x,y,w,40,20);
        Label(g,text,x,y,w,14,main?Color.White:Ink,true,true,40);Hit(id,x,y,w,40);
    }
    void Switch(Graphics g,int x,int y,bool active,bool waiting=false){
        Fill(g,waiting?C(0xCC8628):active?Primary:Skin(0xBBC5D4,0x5E6471),x,y,46,26,13);
        Fill(g,Color.FromArgb(38,0,12,64),x+(active?23:3),y+4,20,20,10);
        Fill(g,Color.White,x+(active?23:3),y+3,20,20,10);
    }
    string SizeText=>total<1024?total+" B":total<1048576?(total/1024d).ToString("0.#")+" KiB":(total/1048576d).ToString("0.##")+" MiB";
    void Draw(Graphics g,float k){
        hits.Clear();g.ScaleTransform(k,k);g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        using(var gradient=new LinearGradientBrush(new Point(0,0),new Point(W,H),Skin(0xE8F0FF,0x232c3b),Skin(0xF6F8FC,0x16191f)))g.FillRectangle(gradient,0,0,W,H);
        if(screen=="visibility"){VisibilityView(g);return;}
        if(InPicker||Transmitting||screen=="sent"){DrawSender(g);return;}
        if(screen=="home"){
            Label(g,"华为分享",19,13,119,19,Ink,true,false,31);
            IconButton(g,"settings",267,12);IconButton(g,"close",307,12);
            Fill(g,Color.FromArgb(14,28,66,120),16,61,328,78,15);
            Fill(g,hover=="visibility"||hover=="toggle"?Hover:Paper,16,59,328,78,15);
            Fill(g,ready?Primary:Mist,30,76,44,44,22);Glyph(g,"share",39,85,26,ready?Color.White:Blue);
            string title=Listening?(choice=="all"?"所有人可见   "+Countdown:"仅分享过的设备可见"):wanted?(worker==null?"等待重连":"正在开启"):"不可见";
            Label(g,title,85,71,161,15,Ink,true);Glyph(g,"arrow",244,90,16,Sub);
            ConnectionLabel(g);
            Switch(g,280,85,wanted,wanted&&!Listening);Hit("visibility",16,59,249,78);Hit("toggle",265,59,79,78);
            Fill(g,Paper,16,149,328,65,14);
            if(hover=="folder")Fill(g,Hover,16,149,250,65,14);
            Glyph(g,"folder",31,169,24,Blue);
            Label(g,"收件文件夹",66,158,177,14,Ink,true);
            string pictures=Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            string tail=Folder.StartsWith(pictures+"\\",StringComparison.OrdinalIgnoreCase)?"图片  /  "+Folder.Substring(pictures.Length+1):Folder;
            if(tail.Length>24)tail=Path.GetPathRoot(Folder)+"…\\"+Path.GetFileName(Folder);
            if(detail=="")Label(g,tail,66,179,194,11.5f,Sub);else Label(g,detail,66,179,194,11,Warning);
            Hit("folder",16,149,244,65);
            Fill(g,hover=="choose"?Muted:Mist,268,165,62,32,16);
            Label(g,"更改",268,165,62,13,Blue,true,true,32);Hit("choose",262,151,81,60);
            Fill(g,hover=="pick"?C(0x0953cc):Primary,16,228,144,42,21);
            Glyph(g,"send",37,239,19,Color.White);
            Label(g,"发送文件",65,235,86,14,Color.White,true,false,28);
            Hit("pick",16,228,144,42);
            Glyph(g,"exit",282,238,16,Sub);Label(g,"退出",302,233,43,13,hover=="exit"?Blue:Sub);Hit("exit",273,226,72,42);
        }else if(screen=="settings"){
            IconButton(g,"back",10,12);Label(g,"设置",47,13,210,19,Ink,true,false,31);
            Label(g,"其他设备看到的名称",20,53,315,12,Sub);
            Fill(g,Paper,18,78,324,42,11);
            if(!editor.Visible)Label(g,device,30,86,288,15,Ink);
            Fill(g,Paper,18,132,324,64,12);Label(g,"登录 Windows 时启动",31,140,220,14,Ink,true);
            Label(g,"仅启动托盘，接收保持关闭",31,161,224,12,Sub);
            Switch(g,281,151,startup);Hit("startup",18,132,324,64);
            Button(g,"back","返回",18,222,155,false);Button(g,"save","保存名称",187,222,155,true);
        }else{
            bool ask=screen=="ask",ok=screen=="success",busy=screen=="progress";
            Fill(g,Paper,0,0,W,H,16);
            Fill(g,Mist,155,18,50,50,25);Glyph(g,ok?"ok":ask?"phone":"share",166,29,28,Blue);
            Label(g,ask?"接收文件？":busy?"正在接收":ok?"已保存到收件文件夹":reason,16,77,328,18,Ink,true,true,30);
            string who=peer!=""?ip+"  ·  "+peer:ip;
            if(screen!="note")Label(g,ok?last:who,20,111,320,14,Sub,false,true);
            if(screen!="note")Label(g,count+" 个文件   ·   "+SizeText,16,137,328,15,Ink,true,true);
            if(busy){
                float frac=total==0?0:Math.Max(0,Math.Min(1,(float)done/total));
                Fill(g,Mist,36,180,238,6,3);if(frac>.001)Fill(g,Blue,36,180,238*frac,6,3);
                Label(g,(frac*100).ToString("0")+"%",278,170,54,13,Blue,true,true);
                Button(g,"cancel","取消接收",22,218,151,false);Button(g,"close","收起",187,218,151,true);
            }else if(ask){
                Label(g,left+" 秒后自动拒绝",14,170,332,12,Sub,false,true);
                Button(g,"no","拒绝",22,218,151,false);Button(g,"yes","接收",187,218,151,true);
            }else if(ok){
                Label(g,count>1?"另有 "+(count-1)+" 个文件":"文件已保存",15,170,330,12,Sub,false,true);
                Button(g,"close","完成",22,218,151,false);Button(g,"folder","打开文件夹",187,218,151,true);
            }else Button(g,"close","知道了",42,218,276,true);
        }
    }
    protected override void OnPaint(PaintEventArgs e){Draw(e.Graphics,scale);}
}
