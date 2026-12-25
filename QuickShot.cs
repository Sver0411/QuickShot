using System.Collections.Generic;
using System.Drawing.Drawing2D;
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Threading;
using System.Runtime.InteropServices;
using Microsoft.Win32;

sealed class QuickShot : NativeWindow, IDisposable {
    [DllImport("user32.dll",SetLastError=true)]
    static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    const string Title="快捷截图";
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Entry="QuickShotShiftAltA";
    readonly NotifyIcon tray=new NotifyIcon();
    readonly ContextMenuStrip menu=new ContextMenuStrip();
    readonly System.Windows.Forms.Timer feedback=new System.Windows.Forms.Timer();
    readonly Icon camera=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
    bool registered;
    const string Pref=@"HKEY_CURRENT_USER\Software\QuickShotShiftAltA";
    readonly ToolStripMenuItem quick=new ToolStripMenuItem("松开直接复制（Ctrl 临时切换）");
    readonly ToolStripMenuItem snap=new ToolStripMenuItem("自动识别窗口");
    [STAThread] static void Main(){
        bool first;
        using(var mutex=new Mutex(true,@"Local\QuickShotShiftAltA_8b671c",out first)){
            if(!first){ MessageBox.Show("快捷截图已在运行。右键托盘相机图标可以设置快捷键。",Title); return; }
            try { if(!SetProcessDpiAwarenessContext(new IntPtr(-4))) SetProcessDPIAware(); }
            catch(EntryPointNotFoundException){ SetProcessDPIAware(); }
            Application.EnableVisualStyles();
            using(var app=new QuickShot()){
                if(app.Start()) Application.Run();
            }
        }
    }
    const int DefaultKey=0x541;
    int binding,id;
    readonly ToolStripMenuItem selectItem=new ToolStripMenuItem();
    KeyDialog settings;
    static int ReadKey(){
        try{
            int value=Convert.ToInt32(Registry.GetValue(Pref,"Hotkey",DefaultKey)??DefaultKey);
            if(KeyDialog.Valid(value))return value;
        }catch{}
        return DefaultKey;
    }
    void RefreshKey(){
        string label=registered?KeyDialog.LabelFor(binding):"未绑定";
        selectItem.Text="鼠标框选    "+label;
        tray.Text="快捷截图 · "+label;
    }
    string ApplyKey(int value,bool save){
        if(!KeyDialog.Valid(value))return "请勾选至少一个修饰键，或单独使用功能键。";
        if(registered&&value==binding)return null;
        int next=id==1?2:1;
        if(!RegisterHotKey(Handle,next,(uint)(0x4000|(value>>8)),(uint)(value&255))){
            int code=Marshal.GetLastWin32Error();
            return code==1409?"该快捷键已被占用，请换一个组合。":"系统无法注册这个组合，请换一个。错误码 "+code;
        }
        try{if(save)Registry.SetValue(Pref,"Hotkey",value);}
        catch{UnregisterHotKey(Handle,next);return "无法保存设置，原快捷键仍然有效。";}
        if(registered)UnregisterHotKey(Handle,id);
        registered=true;id=next;binding=value;RefreshKey();return null;
    }
    void Configure(){
        if(settings!=null){settings.Activate();return;}
        if(selecting)return;
        using(var dialog=new KeyDialog(registered?binding:ReadKey(),v=>ApplyKey(v,true))){
            settings=dialog;
            try{dialog.ShowDialog();}finally{settings=null;}
        }
    }
    sealed class KeyDialog:Form{
        [DllImport("user32.dll")]static extern short GetKeyState(int vk);
        static readonly string[] mods={"Ctrl","Shift","Alt","Win"};
        static readonly int[] bits={2,4,1,8};
        static readonly List<int> keys=new List<int>();
        static KeyDialog(){
            for(int i=65;i<=90;i++)keys.Add(i);
            for(int i=48;i<58;i++)keys.Add(i);
            for(int i=112;i<=135;i++)if(i!=123)keys.Add(i);
            for(int i=96;i<=111;i++)if(i!=108)keys.Add(i);
            keys.AddRange(new[]{32,44,45,46,36,35,33,34,37,38,39,40,19,145,186,187,188,189,190,191,192,219,220,221,222});
        }
        static string NameOf(int key){
            if(key>=48&&key<58)return ((char)key).ToString();
            switch(key){
                case 44:return "PrtSc";case 33:return "PgUp";case 34:return "PgDn";
                case 186:return ";";case 187:return "=";case 188:return ",";case 189:return "-";
                case 190:return ".";case 191:return "/";case 192:return "～";case 219:return "[";
                case 220:return "\\";case 221:return "]";case 222:return "'";
                default:return ((Keys)key).ToString();
            }
        }
        public static bool Valid(int v){
            int k=v&255;
            return v>0&&v<4096&&keys.Contains(k)&&((v>>8)!=0||(k>=112&&k<=135)||k==44||k==19||k==145);
        }
        public static string LabelFor(int v){
            string label="";
            for(int i=0;i<4;i++)if(((v>>8)&bits[i])!=0)label+=mods[i]+" + ";
            return label+NameOf(v&255);
        }
        readonly CheckBox[] options=new CheckBox[4];
        readonly ComboBox main=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,MaxDropDownItems=10};
        readonly Button record=new Button();
        readonly Label info=new Label{TextAlign=ContentAlignment.MiddleLeft};
        readonly Button save=new Button();
        bool listening;
        void Place(Control c,int x,int y,int w,int h){
            c.SetBounds(x,y,w,h);Controls.Add(c);
        }
        int Value{
            get{
                if(main.SelectedIndex<0)return 0;
                int v=keys[main.SelectedIndex];
                for(int i=0;i<4;i++)if(options[i].Checked)v|=bits[i]<<8;
                return v;
            }
        }
        void Error(string msg){info.ForeColor=Color.Firebrick;info.Text=msg;}
        void Preview(){
            listening=false;
            record.Text=LabelFor(Value);
            save.Enabled=Valid(Value);
            if(!save.Enabled){Error("字母和数字需要搭配修饰键使用。");return;}
            info.ForeColor=Color.FromArgb(75,90,110);
            info.Text="点击上方快捷键重新录入，也可以手动选择。";
        }
        void SetValue(int v){
            for(int i=0;i<4;i++)options[i].Checked=((v>>8)&bits[i])!=0;
            main.SelectedIndex=keys.IndexOf(v&255);Preview();
        }
        public KeyDialog(int initial,Func<int,string> apply){
            Font=new Font("Microsoft YaHei UI",10);
            Text="快捷截图 · 快捷键设置";ClientSize=new Size(448,268);
            FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=MinimizeBox=false;
            StartPosition=FormStartPosition.CenterScreen;TopMost=true;ShowIcon=false;
            BackColor=Color.White;AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
            Place(new Label{Text="框选截图快捷键",TextAlign=ContentAlignment.MiddleLeft},22,12,390,30);
            record.FlatStyle=FlatStyle.Flat;record.ForeColor=Color.FromArgb(0,93,179);
            record.BackColor=Color.AliceBlue;record.Font=new Font(Font.FontFamily,13,FontStyle.Bold);
            Place(record,22,47,404,52);
            record.Click+=delegate{listening=true;record.Text="请按下新的组合键…";info.Text="按 Esc 结束录入。含 Win 键的组合建议手动选择。";info.ForeColor=Color.DimGray;save.Enabled=false;};
            for(int i=0;i<4;i++){
                var check=options[i]=new CheckBox{Text=mods[i]};
                Place(check,23+70*i,112,68,29);
                check.CheckedChanged+=delegate{Preview();};
            }
            foreach(int k in keys)main.Items.Add(NameOf(k));
            Place(main,305,112,121,30);main.SelectedIndexChanged+=delegate{Preview();};
            Place(info,22,145,406,48);
            var reset=new Button{Text="恢复默认"};Place(reset,22,209,104,36);
            reset.Click+=delegate{SetValue(DefaultKey);};
            var cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel};
            Place(cancel,236,209,88,36);CancelButton=cancel;
            save.Text="保存";save.FlatStyle=FlatStyle.Flat;save.BackColor=Color.FromArgb(0,103,192);save.ForeColor=Color.White;
            Place(save,334,209,92,36);
            save.Click+=delegate{string error=apply(Value);if(error==null)DialogResult=DialogResult.OK;else Error(error);};
            SetValue(initial);
        }
        protected override bool ProcessCmdKey(ref Message m,Keys data){
            if(!listening)return base.ProcessCmdKey(ref m,data);
            int k=(int)(data&Keys.KeyCode);
            if(k==27){Preview();return true;}
            if(k==16||k==17||k==18||k==91||k==92)return true;
            if(!keys.Contains(k)){Error("该键不支持或由系统保留，请换一个键。");return true;}
            int v=k;
            if((data&Keys.Control)!=0)v|=512;
            if((data&Keys.Shift)!=0)v|=1024;
            if((data&Keys.Alt)!=0)v|=256;
            if(GetKeyState(91)<0||GetKeyState(92)<0)v|=2048;
            SetValue(v);if(save.Enabled)save.Focus();return true;
        }
        protected override void OnKeyDown(KeyEventArgs e){
            if(listening){Message m=new Message();ProcessCmdKey(ref m,e.KeyData);e.SuppressKeyPress=true;}
            base.OnKeyDown(e);
        }
    }
    bool Start(){
        CreateHandle(new CreateParams{Caption="QuickShotShiftAltA_8b671c"});
        string failure=ApplyKey(ReadKey(),false);
        selectItem.Click+=delegate{BeginSelection();};
        menu.Items.Add(selectItem);
        menu.Items.Add("快捷键设置…",null,delegate{Configure();});
        tray.DoubleClick+=delegate{Configure();};
        menu.Items.Add("截取全部屏幕",null,delegate {
            var delay=new System.Windows.Forms.Timer{Interval=250};
            delay.Tick+=delegate{delay.Dispose(); Capture();};
            delay.Start();
        });
        var startup=new ToolStripMenuItem("开机自启");
        string command="\""+Application.ExecutablePath+"\"";
        try { startup.Checked=command == (Registry.GetValue(@"HKEY_CURRENT_USER\"+RunKey,Entry,null) as string); }
        catch { startup.Enabled=false; }
        startup.Click+=delegate{
            try {
                using(var key=Registry.CurrentUser.CreateSubKey(RunKey)){
                    if(startup.Checked) key.DeleteValue(Entry,false);
                    else key.SetValue(Entry,command);
                    startup.Checked=!startup.Checked;
                }
            }catch(Exception e){MessageBox.Show(e.Message,Title);}
        };
        foreach(var item in new[]{snap,quick}){
            string key=item==snap?"Snap":"Quick";
            item.Checked=Convert.ToInt32(Registry.GetValue(Pref,key,item==snap?1:0)??(item==snap?1:0))!=0;
            item.CheckOnClick=true;
            item.Click+=delegate{try{Registry.SetValue(Pref,key,item.Checked?1:0);}catch{}};
            menu.Items.Add(item);
        }
        menu.Items.Add(startup);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出",null,delegate{Application.ExitThread();});
        tray.ContextMenuStrip=menu;
        tray.Icon=camera;
        RefreshKey();
        feedback.Interval=1300;
        feedback.Tick+=delegate{feedback.Stop();RefreshKey();tray.Icon=camera;};
        tray.Visible=true;
        if(failure!=null){
            tray.ShowBalloonTip(4500,"快捷键不可用",failure+" 双击托盘图标重新设置。",ToolTipIcon.Warning);
            var timer=new System.Windows.Forms.Timer{Interval=300};
            timer.Tick+=delegate{timer.Dispose();Configure();};timer.Start();
        }
        return true;
    }
    protected override void WndProc(ref Message m){
        if(m.Msg==0x312 && registered && m.WParam.ToInt32()==id){ BeginSelection(); return; }
        base.WndProc(ref m);
    }
    bool selecting;
    void BeginSelection(){
        if(selecting||settings!=null)return;
        selecting=true;
        try{
            Rectangle r=SystemInformation.VirtualScreen;
            using(var bmp=new Bitmap(r.Width,r.Height,PixelFormat.Format32bppRgb)){
                using(var g=Graphics.FromImage(bmp))g.CopyFromScreen(r.Location,Point.Empty,r.Size);
                using(var picker=new Picker(bmp,r,quick.Checked,snap.Checked)){
                    if(picker.ShowDialog()==DialogResult.OK){
                        using(var part=picker.Result()) CopyImage(part);
                    }
                }
            }
        }catch(Exception e){tray.ShowBalloonTip(3000,"截图失败，请重试",e.Message,ToolTipIcon.Warning);}
        finally{selecting=false;}
    }
    void CopyImage(Bitmap image){
        Clipboard.SetDataObject(image,true,10,60);
        tray.Text="截图已复制 · Ctrl + V 粘贴";
        tray.Icon=SystemIcons.Information;
        feedback.Stop();feedback.Start();
    }
    void Capture(){
        try{
            Rectangle r=SystemInformation.VirtualScreen;
            using(var bmp=new Bitmap(r.Width,r.Height,PixelFormat.Format32bppRgb)){
                using(var g=Graphics.FromImage(bmp)) g.CopyFromScreen(r.Location,Point.Empty,r.Size);
                CopyImage(bmp);
            }
        }catch(Exception e){tray.ShowBalloonTip(3000,"截图失败，请重试",e.Message,ToolTipIcon.Warning);}
    }
    public void Dispose(){
        if(registered) UnregisterHotKey(Handle,id);
        feedback.Dispose();tray.Dispose();menu.Dispose();camera.Dispose();DestroyHandle();
    }
}

sealed class Picker:Form {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,System.Text.StringBuilder buf,int max);
    delegate bool Callback(IntPtr h,IntPtr data);
    [StructLayout(LayoutKind.Sequential)] struct R { public int l,t,r,b; }
    [DllImport("user32.dll")] static extern bool EnumWindows(Callback f,IntPtr data);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h,int index);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out R rect);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h,int attr,out R rect,int n);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h,int attr,out int value,int n);
    readonly List<Rectangle> windows=new List<Rectangle>(),screens=new List<Rectangle>();
    readonly Bitmap shot;
    readonly Rectangle desktop;
    readonly bool quick,snap;
    readonly Font ui=new Font("Microsoft YaHei UI",15,FontStyle.Regular,GraphicsUnit.Pixel);
    readonly Color blue=Color.FromArgb(33,183,250);
    readonly Color[] colors={Color.FromArgb(255,60,67),Color.Gold,Color.DeepSkyBlue,Color.LimeGreen,Color.White,Color.Black};
    readonly int[] widths={2,4,8,14};
    readonly string[] names={"☰","画笔","箭头","矩形","椭圆","","","撤销","重选","取消","复制"};
    readonly int[] sizes={30,60,60,60,60,46,54,60,60,60,72};
    readonly List<Mark> marks=new List<Mark>();
    Rectangle area,bar,hint;
    Point anchor,offset;
    bool edit,drag,moving,manual;
    int tool=1,color,weight=1;
    Mark current;
    string tip;
    public Picker(Bitmap image,Rectangle bounds,bool fast,bool auto){
        shot=image;desktop=bounds;quick=fast;snap=auto;
        Text="快捷截图 - 框选";
        FormBorderStyle=FormBorderStyle.None;AutoScaleMode=AutoScaleMode.None;
        StartPosition=FormStartPosition.Manual;ShowInTaskbar=false;TopMost=true;
        DoubleBuffered=true;Cursor=Cursors.Cross;Bounds=bounds;
        foreach(var s in Screen.AllScreens){var r=s.Bounds;r.Offset(-bounds.X,-bounds.Y);screens.Add(r);}
        if(snap)EnumWindows(delegate(IntPtr h,IntPtr data){
            int hidden;R w;
            if(!IsWindowVisible(h)||IsIconic(h)||(GetWindowLong(h,-20)&0x20)!=0)return true;
            if(DwmGetWindowAttribute(h,14,out hidden,4)==0 && hidden!=0)return true;
            var cls=new System.Text.StringBuilder(128);GetClassName(h,cls,128);
            if(cls.ToString()=="Progman"||cls.ToString()=="WorkerW")return true;
            if(DwmGetWindowAttribute(h,9,out w,16)!=0&&!GetWindowRect(h,out w))return true;
            Rectangle r=Rectangle.Intersect(bounds,Rectangle.FromLTRB(w.l,w.t,w.r,w.b));
            if(r.Width>12&&r.Height>12){r.Offset(-bounds.X,-bounds.Y);windows.Add(r);}
            return true;
        },IntPtr.Zero);
        Point p=Cursor.Position;p.Offset(-bounds.X,-bounds.Y);Hover(p);
    }
    protected override void Dispose(bool disposing){if(disposing){ui.Dispose();if(dim!=null)dim.Dispose();if(bright!=null)bright.Dispose();}base.Dispose(disposing);}
    protected override void OnShown(EventArgs e){base.OnShown(e);Bounds=desktop;Activate();Focus();}
    protected override void OnDeactivate(EventArgs e){
        base.OnDeactivate(e);if(Visible&&DialogResult==DialogResult.None)DialogResult=DialogResult.Cancel;
    }
    static int Limit(int x,int a,int b){return Math.Max(a,Math.Min(x,b));}
    Point Fit(Point p){return new Point(Limit(p.X,0,shot.Width-1),Limit(p.Y,0,shot.Height-1));}
    Rectangle MonitorAt(Point p){foreach(var s in screens)if(s.Contains(p))return s;return screens[0];}
    static Rectangle Box(Point a,Point b){return Rectangle.FromLTRB(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X)+1,Math.Max(a.Y,b.Y)+1);}
    void Dirty(Rectangle r){if(!r.IsEmpty)Invalidate(Rectangle.Inflate(r,3,3));}
    void Change(Rectangle r){
        if(r==area)return;
        // Only repaint the strips whose selection or border changed.
        Rectangle overlap=Rectangle.Intersect(area,r);
        foreach(Rectangle a in new[]{area,r}){
            if(overlap.Width<8||overlap.Height<8){Dirty(a);continue;}
            if(area.Top!=r.Top)Dirty(Rectangle.FromLTRB(a.Left,a.Top,a.Right,overlap.Top+2));
            if(area.Bottom!=r.Bottom)Dirty(Rectangle.FromLTRB(a.Left,overlap.Bottom-2,a.Right,a.Bottom));
            if(area.Left!=r.Left)Dirty(Rectangle.FromLTRB(a.Left,overlap.Top,overlap.Left+2,overlap.Bottom));
            if(area.Right!=r.Right)Dirty(Rectangle.FromLTRB(overlap.Right-2,overlap.Top,a.Right,overlap.Bottom));
        }
        area=r;
    }
    void LabelAt(Point p){
        Dirty(hint);
        var s=MonitorAt(p);
        tip=(area.IsEmpty?"":area.Width+" × "+area.Height+"    ")+(manual?(quick?"松开复制":"松开标注 · Ctrl 直接复制"):((snap?"单击选窗口 · ":"")+"拖动框选 · Esc 取消"));
        int w=TextRenderer.MeasureText(tip,ui).Width+24;
        hint=new Rectangle(Limit(area.IsEmpty?p.X:area.Left,s.Left+4,s.Right-w-4),Limit(area.IsEmpty?p.Y+24:(area.Top<s.Top+40?area.Top+7:area.Top-39),s.Top+4,s.Bottom-38),w,34);
        Dirty(hint);
    }
    void Hover(Point p){
        Rectangle r=Rectangle.Empty;
        if(snap){r=MonitorAt(p);foreach(var win in windows)if(win.Contains(p)){r=win;break;}}
        if(area==r&&!hint.IsEmpty)return;
        Change(r);LabelAt(p);
    }
    void Reset(){
        edit=drag=moving=manual=false;Capture=false;current=null;marks.Clear();
        Dirty(bar);bar=Rectangle.Empty;hint=Rectangle.Empty;Dirty(area);Hover(PointToClient(Cursor.Position));Cursor=Cursors.Cross;
    }
    void Done(){if(!area.IsEmpty&&!drag&&!moving)DialogResult=DialogResult.OK;}
    void Undo(){if(marks.Count>0){Dirty(marks[marks.Count-1].bounds);marks.RemoveAt(marks.Count-1);current=null;}}
    protected override bool ProcessCmdKey(ref Message msg,Keys key){
        if(key==Keys.Escape){DialogResult=DialogResult.Cancel;return true;}
        if(key==Keys.Enter||key==(Keys.Control|Keys.C)){Done();return true;}
        if(edit){
            if(key==(Keys.Control|Keys.Z)){Undo();return true;}
            if(key==Keys.R){Reset();return true;}
            if(key>=Keys.D1&&key<=Keys.D4){tool=(int)key-(int)Keys.D0;Dirty(bar);return true;}
        }
        return base.ProcessCmdKey(ref msg,key);
    }
    Rectangle Button(int i){
        int x=bar.X+5;for(int j=0;j<i;j++)x+=sizes[j];
        return new Rectangle(x+1,bar.Y+5,sizes[i]-2,36);
    }
    void PositionBar(Point p){
        var s=MonitorAt(p);int w=10;foreach(int i in sizes)w+=i;
        int y=area.Bottom+9;
        if(y+46>s.Bottom-4)y=area.Top-55;
        if(y<s.Top+4)y=s.Bottom-58;
        bar=new Rectangle(Limit(area.Right-w,s.Left+4,s.Right-w-4),y,w,46);Dirty(bar);
    }
    protected override void OnMouseDown(MouseEventArgs e){
        if(e.Button==MouseButtons.Right){if(edit)Reset();else DialogResult=DialogResult.Cancel;return;}
        if(e.Button!=MouseButtons.Left)return;
        if(!edit){anchor=Fit(e.Location);Hover(anchor);drag=true;Capture=true;return;}
        if(bar.Contains(e.Location)){
            for(int i=0;i<names.Length;i++)if(Button(i).Contains(e.Location)){
                if(i==0){moving=true;Capture=true;offset=new Point(e.X-bar.X,e.Y-bar.Y);}
                else if(i<=4)tool=i;
                else if(i==5)color=(color+1)%colors.Length;
                else if(i==6)weight=(weight+1)%widths.Length;
                else if(i==7)Undo();
                else if(i==8)Reset();
                else if(i==9)DialogResult=DialogResult.Cancel;
                else Done();
                Dirty(bar);break;
            }
            return;
        }
        if(!area.Contains(e.Location)){Reset();anchor=Fit(e.Location);Hover(anchor);drag=Capture=true;return;}
        if(e.Clicks==2){if(marks.Count>0&&marks[marks.Count-1].points.Count==1)Undo();Done();return;}
        current=new Mark(tool,colors[color],widths[weight],e.Location);marks.Add(current);Dirty(current.bounds);Capture=true;
    }
    protected override void OnMouseMove(MouseEventArgs e){
        Point p=Fit(e.Location);
        if(moving){
            Dirty(bar);var s=MonitorAt(p);bar.Location=new Point(Limit(p.X-offset.X,s.Left,s.Right-bar.Width),Limit(p.Y-offset.Y,s.Top,s.Bottom-bar.Height));Dirty(bar);return;
        }
        if(edit){
            if(current!=null)Dirty(current.Add(new Point(Limit(p.X,area.Left,area.Right-1),Limit(p.Y,area.Top,area.Bottom-1))));
            else Cursor=bar.Contains(p)?(Button(0).Contains(p)?Cursors.SizeAll:Cursors.Hand):Cursors.Cross;
            return;
        }
        if(!drag){Hover(p);return;}
        if(!manual&&Math.Abs(anchor.X-p.X)<3&&Math.Abs(anchor.Y-p.Y)<3)return;
        manual=true;Change(Box(anchor,p));LabelAt(p);
    }
    protected override void OnMouseUp(MouseEventArgs e){
        if(e.Button!=MouseButtons.Left)return;
        if(moving||current!=null){OnMouseMove(e);moving=false;current=null;Capture=false;return;}
        if(!drag)return;
        OnMouseMove(e);drag=false;Capture=false;
        if(area.IsEmpty)return;
        if(quick^((ModifierKeys&Keys.Control)!=0)){Done();return;}
        edit=true;Dirty(hint);hint=Rectangle.Empty;PositionBar(e.Location);
    }
    sealed class Mark{
        public readonly List<Point> points=new List<Point>();
        public Rectangle bounds;
        readonly int kind,width;
        readonly Color ink;
        public Mark(int k,Color c,int w,Point p){kind=k;ink=c;width=w;points.Add(p);bounds=Envelope(p,p);}
        Rectangle Envelope(Point a,Point b){int m=kind==2?width*4+10:width+2;return Rectangle.Inflate(Box(a,b),m,m);}
        public Rectangle Add(Point p){
            Point last=points[points.Count-1];if(last==p)return Rectangle.Empty;
            if(kind==1){points.Add(p);var dirty=Envelope(last,p);bounds=Rectangle.Union(bounds,dirty);return dirty;}
            Rectangle old=bounds;
            if(points.Count==1)points.Add(p);else points[1]=p;
            bounds=Envelope(points[0],p);return Rectangle.Union(old,bounds);
        }
        public void Draw(Graphics g){
            Point a=points[0],b=points[points.Count-1];
            using(var pen=new Pen(ink,width)){
                pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
                if(points.Count==1){using(var brush=new SolidBrush(ink))g.FillEllipse(brush,a.X-width/2,a.Y-width/2,width,width);return;}
                if(kind==1)g.DrawLines(pen,points.ToArray());
                else if(kind==2){using(var cap=new AdjustableArrowCap(3,4,true)){pen.CustomEndCap=cap;g.DrawLine(pen,a,b);}}
                else{
                    Rectangle r=Box(a,b);r.Width--;r.Height--;
                    if(r.Width==0||r.Height==0)g.DrawLine(pen,a,b);
                    else if(kind==3)g.DrawRectangle(pen,r);
                    else g.DrawEllipse(pen,r);
                }
            }
        }
    }
    void DrawMarks(Graphics g,Rectangle clip){
        if(marks.Count==0)return;
        var state=g.Save();
        g.SetClip(area,CombineMode.Intersect);g.SmoothingMode=SmoothingMode.AntiAlias;
        foreach(var m in marks)if(m.bounds.IntersectsWith(clip))m.Draw(g);
        g.Restore(state);
    }
    public Bitmap Result(){
        var output=shot.Clone(area,PixelFormat.Format32bppRgb);
        using(var g=Graphics.FromImage(output)){g.TranslateTransform(-area.X,-area.Y);DrawMarks(g,area);}
        return output;
    }

    sealed class Surface:IDisposable{
        [DllImport("gdi32.dll")]static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")]static extern IntPtr SelectObject(IntPtr dc,IntPtr o);
        [DllImport("gdi32.dll")]static extern bool BitBlt(IntPtr dest,int x,int y,int w,int h,IntPtr src,int a,int b,int op);
        IntPtr dc,bitmap,old;
        public Surface(Bitmap b){
            dc=CreateCompatibleDC(IntPtr.Zero);
            bitmap=b.GetHbitmap();old=SelectObject(dc,bitmap);
        }
        public void Blit(IntPtr target,Rectangle r){
            if(r.Width>0&&r.Height>0)BitBlt(target,r.X,r.Y,r.Width,r.Height,dc,r.X,r.Y,0xcc0020);
        }
        public void Dispose(){SelectObject(dc,old);DeleteObject(bitmap);DeleteDC(dc);}
    }
    Surface bright,dim;
    void Background(Graphics g,Rectangle clip){
        if(bright==null){
            bright=new Surface(shot);
            using(var temp=new Bitmap(shot.Width,shot.Height,PixelFormat.Format32bppRgb)){
                using(var d=Graphics.FromImage(temp))
                using(var brush=new SolidBrush(Color.FromArgb(108,0,0,0))){
                    IntPtr h=d.GetHdc();try{bright.Blit(h,new Rectangle(Point.Empty,shot.Size));}finally{d.ReleaseHdc(h);}
                    d.FillRectangle(brush,0,0,shot.Width,shot.Height);
                }
                dim=new Surface(temp);
            }
        }
        IntPtr target=g.GetHdc();
        try{
            if(!area.Contains(clip))dim.Blit(target,clip);
            bright.Blit(target,Rectangle.Intersect(clip,area));
        }finally{g.ReleaseHdc(target);}
    }
    void Caption(Graphics g,string label,Rectangle box,Color c){
        TextRenderer.DrawText(g,label,ui,box,c,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
    }
    protected override void OnPaintBackground(PaintEventArgs e){}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;var clip=Rectangle.Intersect(e.ClipRectangle,new Rectangle(Point.Empty,shot.Size));
        if(clip.Width<1||clip.Height<1)return;
        Background(g,clip);
        DrawMarks(g,clip);
        if(!area.IsEmpty)using(var pen=new Pen(blue,2))g.DrawRectangle(pen,area.Left,area.Top,area.Width-1,area.Height-1);
        using(var dark=new SolidBrush(Color.FromArgb(25,31,43))){
            if(!edit&&hint.IntersectsWith(clip)){g.FillRectangle(dark,hint);Caption(g,tip,hint,Color.White);}
            if(edit&&bar.IntersectsWith(clip)){
                g.FillRectangle(dark,bar);g.DrawRectangle(Pens.SlateGray,bar);
                for(int i=0;i<names.Length;i++){
                    var b=Button(i);
                    if(i==tool||i==10)using(var fill=new SolidBrush(i==10?Color.FromArgb(0,116,209):Color.FromArgb(41,76,108)))g.FillRectangle(fill,b);
                    if(i==5){
                        g.SmoothingMode=SmoothingMode.AntiAlias;
                        using(var ink=new SolidBrush(colors[color]))g.FillEllipse(ink,b.X+11,b.Y+7,22,22);
                        g.DrawEllipse(Pens.White,b.X+11,b.Y+7,22,22);g.SmoothingMode=SmoothingMode.Default;
                    }else Caption(g,i==6?widths[weight]+"px":names[i],b,i==tool?Color.FromArgb(124,219,255):i==7&&marks.Count==0?Color.Gray:Color.White);
                }
            }
        }
    }
}

