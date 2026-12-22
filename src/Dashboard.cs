using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AnirPC
{
    sealed class Dashboard : Form
    {
        static readonly Color Ground = Color.FromArgb(245,244,239), Surface = Color.White, Ink = Color.FromArgb(26,36,34), Muted = Color.FromArgb(77,92,85),
            Rail = Color.FromArgb(25,42,38), RailHover = Color.FromArgb(46,69,62), RailActive = Color.FromArgb(56,83,72), Line = Color.FromArgb(220,225,219),
            Accent = Color.FromArgb(26,101,75), Light = Color.FromArgb(233,244,237), Copper = Color.FromArgb(164,85,37), Danger = Color.FromArgb(147,42,38);
        readonly Font normal=new Font("Tahoma",9.5f), small=new Font("Tahoma",8.5f), strong=new Font("Tahoma",9.5f,FontStyle.Bold), heading=new Font("Tahoma",24,FontStyle.Bold);
        readonly Panel view=new Panel { Dock=DockStyle.Fill, BackColor=Ground };
        readonly Label status;
        readonly ProcessControl control=new ProcessControl();
        readonly Timer networkTimer=new Timer { Interval=1000 };
        readonly Dictionary<int, RailButton> navigation=new Dictionary<int, RailButton>();
        readonly string[] titles={"العمليات", "حظر التطبيقات", "التطبيقات المثبّتة", "سرعة الشبكة", "سجل الجلسة"};
        readonly string[] descriptions={"شوف إيه اللي شغّال في الخلفية، وتحكّم في عمليات حسابك.","امنع الإرسال والاستقبال لملف تشغيل محدد، وافتحه تاني وقت ما تحب.","أزل برامج سطح المكتب أو تطبيقات ويندوز اللي يسمح بإزالتها.","تابع سرعة كارت الشبكة، وحدد سقف التنزيل وسقف الإرسال كل واحد لوحده.","اللي حصل من وقت ما فتحت البرنامج. السجل على جهازك بس."};
        readonly List<string> audit=new List<string>();
        int section=-1;
        bool busy;
        DataGridView grid;
        TextBox search;
        List<ProcRow> processes=new List<ProcRow>();
        List<BlockRow> blocks=new List<BlockRow>();
        List<InstalledRow> installed=new List<InstalledRow>();
        CheckBox allUsers;
        ComboBox appType, adapters, presets;
        Button stop, pause, resume, block, unblock, remove;
        Label rx, tx, qosStatus, linkStatus;
        TextBox log;
        Plot plot;
        double lastSample;
        long lastRx, lastTx;
        string lastAdapter;
        readonly Stopwatch clock=Stopwatch.StartNew();
        readonly bool preview;

        public Dashboard(bool previewMode=false)
        {
            preview=previewMode;
            Text="ANIR PC | لوحة التحكم";
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Font=normal; BackColor=Ground;
            AutoScaleDimensions=new SizeF(96,96); AutoScaleMode=AutoScaleMode.Dpi;
            MinimumSize=new Size(885,655); Size=new Size(1175,810);
            StartPosition=FormStartPosition.CenterScreen;
            var footer=new Panel { Dock=DockStyle.Bottom, Height=38, BackColor=Surface, Padding=new Padding(17,0,17,0) };
            status=LabelOf("التغييرات بتتم على جهازك بس.",small,Muted); status.Dock=DockStyle.Fill;
            var version=LabelOf("ANIR PC  /  1.0.0",small,Muted,false); version.Dock=DockStyle.Left; version.Width=185;
            footer.Controls.Add(status); footer.Controls.Add(version);
            Controls.Add(view); Controls.Add(BuildRail()); Controls.Add(footer);
            networkTimer.Tick+=(s,e)=>Sample();
            if (!preview) networkTimer.Start();
        }
        protected override async void OnShown(EventArgs e)
        {
            var area=Screen.FromControl(this).WorkingArea;
            Size=new Size(Math.Min(Width,area.Width-22),Math.Min(Height,area.Height-18));
            Location=new Point(area.X+(area.Width-Width)/2,area.Y+(area.Height-Height)/2);
            base.OnShown(e); await Open(0);
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (busy) { e.Cancel=true; return; }
            try { download.Dispose(); } catch (Exception ex) { status.Text=ex.Message; e.Cancel=true; return; }
            networkTimer.Stop(); control.Dispose(); base.OnFormClosing(e);
        }
        Panel BuildRail()
        {
            var rail=new Panel { Dock=DockStyle.Right, Width=210, BackColor=Rail, Padding=new Padding(12,0,12,0) };
            var stack=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=8, Margin=Padding.Empty, Padding=Padding.Empty, BackColor=Rail };
            stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            foreach (int height in new[]{105,47,47,47,47,47}) stack.RowStyles.Add(new RowStyle(SizeType.Absolute,height));
            stack.RowStyles.Add(new RowStyle(SizeType.Percent,100)); stack.RowStyles.Add(new RowStyle(SizeType.Absolute,63));
            var logo=new Panel { Dock=DockStyle.Fill, Margin=new Padding(12,15,12,12) };
            var stamp=new PictureBox { Dock=DockStyle.Right, Width=42, Image=Icon.ToBitmap(), SizeMode=PictureBoxSizeMode.Zoom, TabStop=false };
            var brand=LabelOf("ANIR  PC",new Font("Segoe UI",14.5f,FontStyle.Bold),Surface,false); brand.TextAlign=ContentAlignment.MiddleRight; brand.Dock=DockStyle.Fill;
            logo.Controls.Add(brand); logo.Controls.Add(stamp); stack.Controls.Add(logo,0,0);
            for (int i=0;i<titles.Length;i++)
            {
                int id=i;
                var nav=new RailButton(id) { Text=titles[i], AccessibleName=titles[i], Dock=DockStyle.Fill, Margin=new Padding(0,3,0,3), Font=strong, ForeColor=Surface };
                nav.Click+=async (s,e)=>await Open(id); navigation.Add(i,nav); stack.Controls.Add(nav,0,i+1);
            }
            var note=LabelOf("صلاحيات المسؤول مفعّلة",small,Color.FromArgb(206,224,213)); note.Dock=DockStyle.Fill;
            stack.Controls.Add(note,0,7); rail.Controls.Add(stack); return rail;
        }
        async Task Open(int id)
        {
            if (busy || section == id) return;
            section=id;
            foreach (var kv in navigation) { kv.Value.Active=kv.Key==id; kv.Value.Invalidate(); }
            view.SuspendLayout();
            while(view.Controls.Count>0) { var child=view.Controls[0]; view.Controls.RemoveAt(0); child.Dispose(); }
            var page=new TableLayoutPanel { Dock=DockStyle.Fill, RowCount=2, ColumnCount=1, Padding=new Padding(25,15,25,14), Margin=Padding.Empty };
            page.RowStyles.Add(new RowStyle(SizeType.Absolute,98)); page.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            var header=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=2, Margin=new Padding(0,0,0,11) };
            header.RowStyles.Add(new RowStyle(SizeType.Absolute,55)); header.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            header.Controls.Add(LabelOf(titles[id],heading,Ink),0,0); header.Controls.Add(LabelOf(descriptions[id],normal,Muted),0,1);
            page.Controls.Add(header,0,0);
            var body=id<=2 ? BuildTable(id) : id==3 ? BuildNetwork() : BuildAudit();
            page.Controls.Add(body,0,1); view.Controls.Add(page); view.ResumeLayout();
            if (id<=2 && !preview) await RefreshTable();
            if (id<=2 && preview) { LoadPreviewRows(id); Populate(); }
            if (id==3 && !preview) await ReadQos();
        }
        Label LabelOf(string text,Font font,Color color,bool rtl=true)
        {
            return new Label { Text=text, Font=font, ForeColor=color, RightToLeft=rtl?RightToLeft.Yes:RightToLeft.No,
                TextAlign=ContentAlignment.MiddleLeft, Dock=DockStyle.Fill, Margin=Padding.Empty, AutoEllipsis=true, UseMnemonic=false };
        }
        Button ButtonOf(string text,Func<Task> work, int width=100,bool primary=false,bool destructive=false)
        {
            var b=new Button { Text=text, AccessibleName=text, Width=width, Height=35, Font=strong, FlatStyle=FlatStyle.Flat,
                BackColor=primary?Accent:Surface, ForeColor=primary?Surface:destructive?Danger:Ink,
                UseVisualStyleBackColor=false, RightToLeft=RightToLeft.Yes, Margin=new Padding(5,3,0,3), UseMnemonic=false };
            b.FlatAppearance.BorderColor=primary?Accent:Line;
            b.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(20,83,61):Light;
            b.Click+=async (s,e)=> { if (!busy) await work(); };
            return b;
        }
        FlowLayoutPanel Bar()
        {
            return new FlowLayoutPanel { FlowDirection=FlowDirection.RightToLeft, WrapContents=false, Height=46, Dock=DockStyle.Fill, Margin=Padding.Empty, Padding=new Padding(0,2,0,0) };
        }
        Control BuildTable(int id)
        {
            var table=new TableLayoutPanel { Dock=DockStyle.Fill, RowCount=4, ColumnCount=1, Margin=Padding.Empty };
            table.RowStyles.Add(new RowStyle(SizeType.Absolute,46)); table.RowStyles.Add(new RowStyle(SizeType.Absolute,47));
            table.RowStyles.Add(new RowStyle(SizeType.Percent,100)); table.RowStyles.Add(new RowStyle(SizeType.Absolute,43));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            var filters=Bar(); var actions=Bar();
            var searchLabel=LabelOf("بحث",strong,Ink); searchLabel.Dock=DockStyle.None; searchLabel.Size=new Size(38,35); searchLabel.Margin=new Padding(5,3,0,3);
            search=new TextBox { AccessibleName="بحث", RightToLeft=RightToLeft.Yes, Width=id==2?189:222, BorderStyle=BorderStyle.FixedSingle, Margin=new Padding(8,9,4,1), Font=normal };
            search.TextChanged+=(s,e)=>Populate();
            filters.Controls.Add(searchLabel); filters.Controls.Add(search); filters.Controls.Add(ButtonOf("تحديث",RefreshTable,73));
            if (id==0)
            {
                stop=ButtonOf("إنهاء العملية",()=>ProcessAction(0),112,destructive:true); pause=ButtonOf("تعليق",()=>ProcessAction(1),81); resume=ButtonOf("استئناف",()=>ProcessAction(2),86);
                actions.Controls.Add(pause); actions.Controls.Add(resume); actions.Controls.Add(stop);
                block=ButtonOf("حظر النت",BlockProcess,100); actions.Controls.Add(block);
            }
            else if (id==1)
            {
                actions.Controls.Add(ButtonOf("اختيار ملف تشغيل وحظره",PickBlock,183,true));
                unblock=ButtonOf("إلغاء الحظر المحدد",Unblock,150); actions.Controls.Add(unblock);
            }
            else
            {
                appType=NewCombo("نوع التطبيقات",141); appType.Items.AddRange(new object[]{"برامج سطح المكتب", "تطبيقات ويندوز"}); appType.SelectedIndex=0;
                allUsers=new CheckBox { Text="كل الحسابات", AccessibleName="عرض تطبيقات كل الحسابات", RightToLeft=RightToLeft.Yes, AutoSize=true, Margin=new Padding(7,11,3,0), Visible=false };
                filters.Controls.Add(appType); filters.Controls.Add(allUsers);
                appType.SelectedIndexChanged+=async (s,e)=> { allUsers.Visible=appType.SelectedIndex==1; if(!preview) await RefreshTable(); };
                allUsers.CheckedChanged+=async (s,e)=> { if(!preview) await RefreshTable(); };
                remove=ButtonOf("إزالة التطبيق المحدد",RemoveApp,158,destructive:true); actions.Controls.Add(remove);
                actions.Controls.Add(ButtonOf("إعدادات ويندوز",()=>Run(()=>{Installed.OpenSettings();return "فتحت إعدادات التطبيقات.";}),129));
            }
            grid=NewGrid();
            if(id==0) { Column("العملية",28); Column("المعرّف",11); Column("النوع",24); Column("الحالة",23); }
            if(id==1) { Column("الملف",26); Column("المسار",53); Column("الاتجاه",21); }
            if(id==2) { Column("التطبيق",46); Column("النوع",13); Column("الإصدار",19); Column("الحالة",22); }
            grid.SelectionChanged+=(s,e)=>SelectionState();
            table.Controls.Add(filters,0,0); table.Controls.Add(actions,0,1); table.Controls.Add(grid,0,2);
            var help=id==0?"التعليق مؤقت. البرنامج يحاول يستأنف العمليات اللي علّقها لما تقفله.":id==1?"القواعد بتفضل بعد إعادة التشغيل. إلغاء الحظر بيشيل قواعد ANIR PC فقط.":"إزالة حزمة ممكن تمسح بياناتها. مكوّنات النظام المحمية مش قابلة للإزالة هنا.";
            table.Controls.Add(LabelOf(help,small,Muted),0,3); SelectionState(); return table;
        }
        DataGridView NewGrid()
        {
            var g=new DataGridView { Dock=DockStyle.Fill, Margin=Padding.Empty, RightToLeft=RightToLeft.Yes, ReadOnly=true, MultiSelect=false, RowHeadersVisible=false, ShowCellToolTips=true,
                AllowUserToAddRows=false, AllowUserToDeleteRows=false, AllowUserToResizeRows=false, AllowUserToOrderColumns=false, BorderStyle=BorderStyle.FixedSingle,
                SelectionMode=DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill, EnableHeadersVisualStyles=false,
                BackgroundColor=Surface, GridColor=Line, CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal, ScrollBars=ScrollBars.Vertical,
                ColumnHeadersHeight=39, ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing, AccessibleName="النتائج" };
            g.RowTemplate.Height=33;
            g.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle { BackColor=Color.FromArgb(234,237,232), ForeColor=Ink, Font=strong, Alignment=DataGridViewContentAlignment.MiddleLeft, Padding=new Padding(6,0,6,0) };
            g.DefaultCellStyle=new DataGridViewCellStyle { BackColor=Surface, ForeColor=Ink, Font=normal, SelectionBackColor=Light, SelectionForeColor=Ink, Alignment=DataGridViewContentAlignment.MiddleLeft, Padding=new Padding(6,0,6,0), WrapMode=DataGridViewTriState.False };
            g.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(250,251,249); return g;
        }
        void Column(string text,float width)
        {
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText=text, FillWeight=width, MinimumWidth=49, SortMode=DataGridViewColumnSortMode.NotSortable });
        }
        async Task RefreshTable()
        {
            await Run(()=>
            {
                if(section==0) processes=control.Scan();
                else if(section==1) blocks=Firewall.List();
                else installed=packaged?Installed.Apps(machineScope):Installed.Desktop();
                return section==0?"العمليات: "+processes.Count:section==1?"التطبيقات اللي عليها قواعد حظر: "+blocks.Count:"التطبيقات: "+installed.Count;
            },Populate,false);
        }
        void LoadPreviewRows(int id)
        {
            if(id==0) processes=control.Scan();
            if(id==1) { try { blocks=Firewall.List(); } catch { } }
            if(id==2) { try { installed=Installed.Desktop(); } catch { } }
        }
        bool packaged, machineScope;
        static string Ltr(string value) => "\u202A"+new string((value??"").Where(c=>c!='\u202A'&&c!='\u202B'&&c!='\u202C'&&c!='\u202D'&&c!='\u202E'&&c!='\u2066'&&c!='\u2067'&&c!='\u2068'&&c!='\u2069').ToArray())+"\u202C";
        static string DisplayName(string value) => (value??"").Any(c=>c>='\u0590'&&c<='\u08FF') ? value : Ltr(value);
        void Populate()
        {
            if (grid==null || grid.IsDisposed) return;
            var selected=grid.CurrentRow?.Tag;
            string filter=search?.Text?.Trim()??"";
            bool Match(params string[] values) => filter.Length==0 || values.Any(s=>s!=null && s.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0);
            grid.SuspendLayout(); grid.Rows.Clear();
            if(section==0) foreach(var r in processes.Where(r=>Match(r.Name,r.Pid.ToString(),r.Path,r.SessionKind)))
            {
                var row=grid.Rows[grid.Rows.Add(DisplayName(r.Name),r.Pid,r.SessionKind,control.IsPaused(r.Pid)?"معلّقة":r.Manage?"شغّالة":"محمية / عرض فقط")]; row.Tag=r; row.Cells[0].ToolTipText=r.Path;
            }
            if(section==1) foreach(var r in blocks.Where(r=>Match(r.Path)))
            {
                var row=grid.Rows[grid.Rows.Add(Ltr(Path.GetFileName(r.Path)),Ltr(r.Path),r.Directions==3?"إرسال واستقبال":r.Directions==1?"استقبال فقط":"إرسال فقط")]; row.Tag=r; row.Cells[1].ToolTipText=r.Path;
            }
            if(section==2) foreach(var r in installed.Where(r=>Match(r.Name,r.Kind,r.Detail)))
            {
                var row=grid.Rows[grid.Rows.Add(DisplayName(r.Name),Ltr(r.Kind),Ltr(r.Detail),r.Protected?"محمية":string.IsNullOrWhiteSpace(r.Command)&&r.Kind=="Win32"?"من إعدادات ويندوز":"قابلة للإزالة")]; row.Tag=r; row.Cells[0].ToolTipText=r.Id;
            }
            grid.ClearSelection(); grid.CurrentCell=null;
            if(selected!=null) foreach(DataGridViewRow row in grid.Rows)
            {
                bool same = selected is ProcRow a && row.Tag is ProcRow b && a.Pid==b.Pid && a.Start==b.Start ||
                    selected is BlockRow c && row.Tag is BlockRow d && c.Path==d.Path || selected is InstalledRow x && row.Tag is InstalledRow y && x.Id==y.Id && x.Kind==y.Kind;
                if(same) { grid.CurrentCell=row.Cells[0]; row.Selected=true; break; }
            }
            grid.ResumeLayout(); SelectionState();
        }
        T Selected<T>() where T:class => grid?.CurrentRow?.Tag as T;
        void SelectionState()
        {
            if(busy) return;
            if(section==0)
            {
                var r=Selected<ProcRow>(); bool managed=r?.Manage==true; bool held=managed && control.IsPaused(r.Pid);
                if(stop!=null) stop.Enabled=managed;
                if(pause!=null) pause.Enabled=managed&&!held;
                if(resume!=null) resume.Enabled=held;
                if(block!=null) block.Enabled=managed;
            }
            if(section==1 && unblock!=null) unblock.Enabled=Selected<BlockRow>()!=null;
            if(section==2 && remove!=null) { var r=Selected<InstalledRow>(); remove.Enabled=r!=null&&!r.Protected&&(r.Kind!="Win32"||!string.IsNullOrWhiteSpace(r.Command)); }
        }
        async Task ProcessAction(int action)
        {
            var row=Selected<ProcRow>(); if(row?.Manage!=true) return;
            if(action!=2&&!Confirm(action==0?"إنهاء العملية":"تعليق العملية",row.Name+"  ("+row.Pid+")",action==0?"لو فيه شغل مش محفوظ، ممكن يضيع.":"التطبيق هيتوقف عن الاستجابة لحد ما تضغط استئناف.",action==0?"إنهاء":"تعليق",action==0)) return;
            await Run(()=>
            {
                if(action==0) control.Kill(row); else if(action==1) control.Pause(row); else control.Resume(row);
                return (action==0?"انتهت العملية: ":action==1?"اتعلّقت العملية: ":"اتستأنفت العملية: ")+row.Name;
            },null,true);
            await RefreshTable();
        }
        async Task BlockProcess() { var r=Selected<ProcRow>(); if(r?.Manage==true) await BlockPath(r.Path); }
        async Task PickBlock()
        {
            using(var dialog=new OpenFileDialog { Title="اختار ملف تشغيل التطبيق", Filter="ملفات تشغيل Windows (*.exe)|*.exe", CheckFileExists=true, Multiselect=false, RestoreDirectory=true })
                if(dialog.ShowDialog(this)==DialogResult.OK) await BlockPath(dialog.FileName);
        }
        async Task BlockPath(string path)
        {
            if(!Confirm("حظر اتصال التطبيق",path,"الحظر دائم وبيشمل الشبكة المحلية والإنترنت للملف ده. تقدر تلغيه من شاشة حظر التطبيقات.","حظر")) return;
            await Run(()=> { Firewall.Set(path,true); return "اتحفظت قاعدتا منع الإرسال والاستقبال: "+Path.GetFileName(path); },null,true);
            if(section==1) await RefreshTable();
        }
        async Task Unblock()
        {
            var r=Selected<BlockRow>(); if(r==null) return;
            await Run(()=> { Firewall.Set(r.Path,false); return "اتشال حظر ANIR PC عن "+Path.GetFileName(r.Path); },null,true); await RefreshTable();
        }
        async Task RemoveApp()
        {
            var r=Selected<InstalledRow>(); if(r==null||r.Protected) return;
            bool all=allUsers.Visible&&allUsers.Checked;
            string scope=r.Kind=="MSIX"?(all?"الإزالة من كل الحسابات الحالية. البيانات والإعدادات ممكن تضيع. الحزم الأساسية تفضل محمية.":"الإزالة من الحساب اللي بيشغّل البرنامج. ممكن تفقد بيانات التطبيق."):"هيفتح برنامج الإزالة الخاص بالتطبيق. كمل منه؛ مفيش حذف ملفات يدوي.";
            if(!Confirm("إزالة التطبيق",r.Name,scope,r.Kind=="MSIX"?"إزالة":"فتح أداة الإزالة",true,r.Kind=="MSIX")) return;
            if(r.Kind=="MSIX")
            {
                await Run(()=>{Installed.RemovePackage(r,all); return "اتشالت الحزمة: "+r.Name;},null,true); await RefreshTable();
            }
            else await Run(()=> { Installed.StartDesktop(r); return "اتطلب فتح أداة الإزالة لـ "+r.Name+". كمل فيها وبعدين حدّث القائمة."; },null,true,true);
        }
        bool Confirm(string title,string item,string body,string label,bool destructive=false,bool typed=false)
        {
            using(var dialog=new Form { Text=title, FormBorderStyle=FormBorderStyle.FixedDialog, MaximizeBox=false, MinimizeBox=false, ShowInTaskbar=false,
                StartPosition=FormStartPosition.CenterParent, ClientSize=new Size(500,typed?260:211), BackColor=Surface, Font=normal, RightToLeft=RightToLeft.Yes, Icon=Icon })
            {
                var layout=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=typed?5:4, Padding=new Padding(17,12,17,9) };
                foreach(int h in new[]{37,42,57}) layout.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
                if(typed) layout.RowStyles.Add(new RowStyle(SizeType.Absolute,47));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
                layout.Controls.Add(LabelOf(title,heading,destructive?Danger:Ink),0,0); layout.Controls.Add(LabelOf(item,strong,Ink),0,1);
                var explanation=LabelOf(body,normal,Muted); explanation.AutoEllipsis=false; layout.Controls.Add(explanation,0,2);
                var actions=Bar(); var cancel=ButtonOf("رجوع",()=>Task.CompletedTask,81); cancel.DialogResult=DialogResult.Cancel;
                var yes=ButtonOf(label,()=>Task.CompletedTask,label.Length>10?137:92,!destructive,destructive); yes.DialogResult=DialogResult.OK;
                if(typed)
                {
                    var verification=Bar(); verification.Controls.Add(LabelOf("اكتب «إزالة» للتأكيد:",strong,Ink)); verification.Controls[0].Dock=DockStyle.None; verification.Controls[0].Size=new Size(146,32);
                    var check=new TextBox { AccessibleName="اكتب إزالة للتأكيد", Width=157, RightToLeft=RightToLeft.Yes, Margin=new Padding(4,6,0,0) };
                    yes.Enabled=false; check.TextChanged+=(s,e)=>yes.Enabled=check.Text.Trim()=="إزالة"; verification.Controls.Add(check); layout.Controls.Add(verification,0,3);
                }
                actions.Controls.Add(cancel); actions.Controls.Add(yes); layout.Controls.Add(actions,0,typed?4:3); dialog.Controls.Add(layout);
                dialog.CancelButton=cancel; dialog.Shown+=(s,e)=>cancel.Focus(); return dialog.ShowDialog(this)==DialogResult.OK;
            }
        }
        readonly DownloadLimit download=new DownloadLimit();
        NumericUpDown downloadChoice;
        Label downloadStatus, delivered;
        long lastDelivered,lastLimit;
        bool probed;
        string driverState="";
        static readonly long[] UploadRates={0,64000,128000,256000,500000,1000000,2000000,5000000,10000000,20000000,50000000,100000000,250000000,1000000000};
        ComboBox NewCombo(string name,int width)=>new ComboBox { AccessibleName=name, Width=width, DropDownStyle=ComboBoxStyle.DropDownList, RightToLeft=RightToLeft.Yes, Font=normal, IntegralHeight=true, Margin=new Padding(5,8,0,1) };
        Label ActionLabel(string text,int width)
        {
            var b=LabelOf(text,strong,Ink); b.Dock=DockStyle.None; b.Size=new Size(width,35); b.Margin=new Padding(4,3,0,0); return b;
        }
        Control BuildNetwork()
        {
            var p=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=8, Margin=Padding.Empty };
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            p.RowStyles.Add(new RowStyle(SizeType.Absolute,45)); p.RowStyles.Add(new RowStyle(SizeType.Absolute,86)); p.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            foreach(int h in new[]{29,44,29,44,41}) p.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
            var nic=Bar(); adapters=NewCombo("كارت الشبكة",214);
            nic.Controls.Add(ActionLabel("كارت الشبكة",99)); nic.Controls.Add(adapters);
            nic.Controls.Add(ButtonOf("تحديث الكروت",()=>{LoadAdapters();return Task.CompletedTask;},104));
            linkStatus=LabelOf("",small,Muted); linkStatus.Dock=DockStyle.None; linkStatus.Size=new Size(132,35); nic.Controls.Add(linkStatus);
            p.Controls.Add(nic,0,0);
            var cards=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=3, RowCount=1, Margin=new Padding(0,3,0,7) };
            foreach(int i in new[]{0,1,2}) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
            cards.Controls.Add(Metric("المُسلّم للتطبيقات تحت الحد",Copper,out delivered, true),0,0);
            cards.Controls.Add(Metric("إرسال كارت الشبكة",Copper,out tx),1,0); cards.Controls.Add(Metric("استقبال كارت الشبكة",Accent,out rx,true),2,0);
            p.Controls.Add(cards,0,1);
            plot=new Plot { Dock=DockStyle.Fill, AccessibleName="آخر 60 ثانية من الإرسال والاستقبال لكارت الشبكة", Margin=new Padding(0,3,0,5), BackColor=Surface, ForeColor=Muted, Font=small };
            p.Controls.Add(plot,0,2);
            downloadStatus=LabelOf("الحد للتنزيل اللي ويندوز بيوصله للتطبيقات، وبيوقف لما تقفل البرنامج.",small,Muted); p.Controls.Add(downloadStatus,0,3);
            var incoming=Bar();
            downloadChoice=new NumericUpDown { Minimum=100, Maximum=30000, Value=download.Rate==0?1000:Math.Max(100,Math.Min(30000,download.Rate/8000)),
                Increment=100, DecimalPlaces=0, ThousandsSeparator=false, Width=83, AccessibleName="الحد بالكيلوبايت في الثانية من 100 إلى 30000", RightToLeft=RightToLeft.No, Margin=new Padding(4,8,0,0) };
            incoming.Controls.Add(ActionLabel("حد التنزيل",87)); incoming.Controls.Add(downloadChoice); incoming.Controls.Add(ActionLabel("كيلوبايت/ث",83));
            incoming.Controls.Add(ButtonOf("تطبيق",()=>ApplyDownload((long)downloadChoice.Value*8000),73,true));
            incoming.Controls.Add(ButtonOf("بلا حد",()=>ApplyDownload(0),74)); p.Controls.Add(incoming,0,4);
            qosStatus=LabelOf("حد الإرسال سياسة ويندوز محفوظة، وبتطبق على الحركة المطابقة.",small,Muted); p.Controls.Add(qosStatus,0,5);
            var outgoing=Bar(); presets=NewCombo("الحد الأقصى للإرسال",168);
            foreach(long rate in UploadRates) presets.Items.Add(rate==0?"بلا حد من البرنامج":FormatSpeed(rate)); presets.SelectedIndex=0;
            outgoing.Controls.Add(ActionLabel("حد الإرسال",87)); outgoing.Controls.Add(presets); outgoing.Controls.Add(ButtonOf("تطبيق",ApplyQos,73,true)); p.Controls.Add(outgoing,0,6);
            p.Controls.Add(LabelOf("العدادات للكارت المحدد. بعض حركة التحكم مستثناة من حد التنزيل؛ البيانات ممكن توصل للكارت قبل ما البرنامج يحدّها.",small,Muted),0,7);
            adapters.SelectedIndexChanged+=(s,e)=>{ lastAdapter=null; lastSample=0; if(!preview) { plot?.Reset(); Sample(); } };
            if(preview)
            {
                LoadAdapters(); networkTimer.Start();
            }
            else LoadAdapters();
            UpdateDownloadStatus(); return p;
        }
        Control Metric(string title,Color color,out Label value,bool last=false)
        {
            var box=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=2, BackColor=Surface, Padding=new Padding(11,3,11,4), Margin=new Padding(last?0:5,0,last?0:5,0) };
            box.RowStyles.Add(new RowStyle(SizeType.Absolute,25)); box.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            box.Controls.Add(LabelOf(title,small,Muted),0,0); value=LabelOf("—",new Font("Tahoma",15,FontStyle.Bold),color); box.Controls.Add(value,0,1); return box;
        }
        sealed class AdapterItem
        {
            public NetworkInterface Nic;
            public override string ToString()=>Nic.Name;
        }
        void LoadAdapters()
        {
            try
            {
                var previous=(adapters.SelectedItem as AdapterItem)?.Nic.Id;
                var nics=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.NetworkInterfaceType!=NetworkInterfaceType.Loopback).OrderByDescending(n=>n.OperationalStatus==OperationalStatus.Up)
                    .ThenByDescending(n=> { try { return n.GetIPProperties().GatewayAddresses.Count>0; } catch(NetworkInformationException) { return false; } }).ThenBy(n=>n.Name).ToArray();
                adapters.Items.Clear(); foreach(var nic in nics) adapters.Items.Add(new AdapterItem { Nic=nic });
                if(nics.Length>0) { int ix=Array.FindIndex(nics,n=>n.Id==previous); adapters.SelectedIndex=ix>=0?ix:0; }
                else linkStatus.Text="مفيش كارت متاح";
                lastSample=0; lastAdapter=null;
            }
            catch(NetworkInformationException) { linkStatus.Text="ويندوز ما قرأش الكروت"; }
        }
        static string FormatSpeed(double bits)
        {
            double bytes=bits/8.0;
            if(bytes>=1000000) return (bytes/1000000).ToString("0.##",CultureInfo.InvariantCulture)+" ميجابايت/ث";
            if(bytes>=1000) return (bytes/1000).ToString("0.#",CultureInfo.InvariantCulture)+" كيلوبايت/ث";
            return bytes.ToString("0",CultureInfo.InvariantCulture)+" بايت/ث";
        }
        void Sample()
        {
            if(section!=3 || plot==null || plot.IsDisposed) return;
            try
            {
                var nic=(adapters?.SelectedItem as AdapterItem)?.Nic;
                var time=clock.Elapsed.TotalSeconds;
                var delivering=download.Delivered; var active=download.Rate;
                if(nic==null) { linkStatus.Text="مفيش كارت متاح"; rx.Text=tx.Text="—"; }
                else
                {
                    var stats=nic.GetIPStatistics(); double elapsed=time-lastSample;
                    if(lastAdapter==nic.Id && lastSample>0 && elapsed>0.25)
                    {
                        double receive=Math.Max(0,stats.BytesReceived-lastRx)*8/elapsed, transmit=Math.Max(0,stats.BytesSent-lastTx)*8/elapsed;
                        rx.Text=FormatSpeed(receive); tx.Text=FormatSpeed(transmit); plot.Add(receive,transmit);
                        delivered.Text=active==0?"بلا حد":lastLimit==active&&delivering>=lastDelivered?FormatSpeed((delivering-lastDelivered)*8/elapsed):"جاري القياس";
                    }
                    lastRx=stats.BytesReceived; lastTx=stats.BytesSent; lastAdapter=nic.Id;
                    linkStatus.Text="عداد الكارت مباشر";
                }
                lastSample=time; lastDelivered=delivering; lastLimit=active; UpdateDownloadStatus();
            }
            catch(NetworkInformationException) { rx.Text=tx.Text="—"; linkStatus.Text="عداد الكارت غير متاح"; lastSample=0; }
        }
        void UpdateDownloadStatus()
        {
            if(downloadStatus==null||downloadStatus.IsDisposed) return;
            long rate=download.Rate;
            var failed=download.Failure;
            downloadStatus.ForeColor=failed!=null?Danger:rate>0?Accent:Muted;
            downloadStatus.Text=failed??(rate>0?"حد موحّد شغّال: "+FormatSpeed(rate)+". بيوقف لما تقفل البرنامج.":string.IsNullOrEmpty(driverState)?"بلا حد للتنزيل. الحد بيشتغل طول ما البرنامج مفتوح.":driverState);
        }
        async Task ApplyDownload(long bps)
        {
            try
            {
                await Run(()=>
                {
                    try { download.Set(bps); driverState=""; }
                    catch(Exception ex) { driverState=download.Rate>0?"الحد القديم لسه شغّال. "+ex.Message:"حد التنزيل مش شغّال. "+ex.Message; throw; }
                    return bps==0?"اتشال حد التنزيل.":"حد التنزيل الشغّال: "+FormatSpeed(bps);
                },UpdateDownloadStatus,true);
            }
            finally { UpdateDownloadStatus(); }
        }
        async Task ReadQos()
        {
            long rate=0; bool found=false;
            await Run(()=>
            {
                if(!probed)
                {
                    probed=true;
                    try { DownloadLimit.Probe(); } catch(Exception ex) { driverState="حد التنزيل مش شغّال. "+ex.Message; }
                }
                rate=Qos.Read(); found=true;
                return "حد الإرسال الحالي: "+(rate==0?"بلا حد من البرنامج":FormatSpeed(rate));
            },()=>
            {
                var index=Array.FindIndex(UploadRates,p=>Qos.Matches(p,rate)); if(index>=0) presets.SelectedIndex=index;
                qosStatus.Text="حد الإرسال المحفوظ: "+(rate==0?"بلا حد من البرنامج":FormatSpeed(rate)); UpdateDownloadStatus();
            },false);
            if(!found) qosStatus.Text="قراءة سياسة الإرسال مش متاحة على الجهاز ده.";
            UpdateDownloadStatus();
        }
        async Task ApplyQos()
        {
            int index=presets.SelectedIndex; if(index<0) return;
            long rate=UploadRates[index]; bool active=false;
            await Run(() => { active=Qos.Set(rate); return active?"ويندوز أكد حالة سياسة الإرسال.":"السياسة اتحفظت، لكن ويندوز ما أكدش إنها فعّالة."; },() =>
            { qosStatus.Text=active?(rate==0?"اتشال حد الإرسال اللي عمله البرنامج.":"سياسة الإرسال فعّالة: "+FormatSpeed(rate)):"السياسة اتحفظت لكن تفعيلها مش مؤكّد. ممكن سياسة تانية تكون أولى منها."; },true);
        }
        Control BuildAudit()
        {
            var p=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=2, Margin=Padding.Empty };
            p.RowStyles.Add(new RowStyle(SizeType.Absolute,47)); p.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var buttons=Bar(); buttons.Controls.Add(ButtonOf("نسخ السجل",()=> { try { if(audit.Count>0) Clipboard.SetText(log.Text); } catch { status.Text="تعذّر نسخ السجل."; } return Task.CompletedTask; },115));
            p.Controls.Add(buttons,0,0);
            log=new TextBox { Multiline=true, ReadOnly=true, Dock=DockStyle.Fill, ScrollBars=ScrollBars.Vertical, BorderStyle=BorderStyle.FixedSingle, RightToLeft=RightToLeft.Yes,
                AccessibleDescription="سجل العمليات والأخطاء في الجلسة الحالية", BackColor=Surface, Text=audit.Count==0?"لسه مفيش عمليات في الجلسة دي.":string.Join(Environment.NewLine,audit) };
            p.Controls.Add(log,0,1);return p;
        }
        async Task Run(Func<string> work,Action onSuccess=null,bool record=true,bool useUi=false)
        {
            if(busy||preview) return;
            if(section==2 && appType!=null && !appType.IsDisposed) { packaged=appType.SelectedIndex==1; machineScope=packaged&&allUsers.Checked; }
            busy=true; view.Enabled=false; UseWaitCursor=true; status.ForeColor=Muted; status.Text="جاري التنفيذ…";
            try
            {
                string message=useUi?work():await Task.Run(work);
                status.Text=message;
                if(record) Audit(message);
                onSuccess?.Invoke();
            }
            catch(Exception ex)
            {
                status.ForeColor=Danger; status.Text="العملية ما كملتش. التفاصيل في سجل الجلسة.";
                Audit(ex.GetBaseException().Message);
                if(record) MessageBox.Show(this,ex.GetBaseException().Message,"العملية ما كملتش",MessageBoxButtons.OK,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button1,MessageBoxOptions.RtlReading|MessageBoxOptions.RightAlign);
            }
            finally { busy=false; UseWaitCursor=false; view.Enabled=true; SelectionState(); }
        }
        void Audit(string text)
        {
            audit.Insert(0,DateTime.Now.ToString("HH:mm:ss")+"  |  "+text);
            if(audit.Count>120) audit.RemoveAt(120);
            if(log!=null&&!log.IsDisposed) log.Text=string.Join(Environment.NewLine,audit);
        }
        internal async Task MakeScreens(string dir)
        {
            Directory.CreateDirectory(dir);
            for(int i=0;i<titles.Length;i++)
            {
                await Open(i); await Task.Delay(i==3?2200:350); Refresh();
                string file=Path.Combine(dir,"0"+(i+1)+".png");
                using(var bmp=new Bitmap(Width,Height))
                {
                    bool visible=false;
                    try
                    {
                        using(var g=Graphics.FromImage(bmp)) g.CopyFromScreen(Location,Point.Empty,bmp.Size);
                        visible=bmp.GetPixel(bmp.Width-20,155).GetBrightness()<0.6 && bmp.GetPixel(80,120).GetBrightness()>0.7;
                    }
                    catch(System.ComponentModel.Win32Exception) { }
                    if(!visible) DrawToBitmap(bmp,new Rectangle(Point.Empty,bmp.Size));
                    bmp.Save(file,System.Drawing.Imaging.ImageFormat.Png);
                }
            }
        }
        sealed class RailButton:Button
        {
            readonly int glyph; public bool Active; bool hover;
            public RailButton(int g) { glyph=g; FlatStyle=FlatStyle.Flat; TabStop=true; Cursor=Cursors.Hand; }
            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e);hover=true;Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e);hover=false;Invalidate(); }
            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e);Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e);Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics; g.Clear(Active?RailActive:hover?RailHover:Rail); g.SmoothingMode=SmoothingMode.AntiAlias;
                if(Active) using(var brush=new SolidBrush(Color.FromArgb(183,219,194))) g.FillRectangle(brush,Width-3,5,3,Height-10);
                TextRenderer.DrawText(g,Text,Font,new Rectangle(8,0,Width-46,Height),ForeColor,TextFormatFlags.Right|TextFormatFlags.VerticalCenter|TextFormatFlags.RightToLeft|TextFormatFlags.NoPrefix);
                var state=g.Save(); g.TranslateTransform(Width-33,(Height-17)/2f);
                using(var p=new Pen(Color.FromArgb(226,239,231),1.5f) { StartCap=LineCap.Round, EndCap=LineCap.Round, LineJoin=LineJoin.Round })
                {
                    if(glyph==0) { g.DrawRectangle(p,1,2,16,12); g.DrawLines(p,new[]{new Point(3,9),new Point(6,9),new Point(8,5),new Point(10,11),new Point(12,7),new Point(15,7)}); }
                    else if(glyph==1) { g.DrawLines(p,new[]{new Point(9,1),new Point(16,4),new Point(15,10),new Point(12,14),new Point(9,17),new Point(5,14),new Point(2,10),new Point(2,4),new Point(9,1)});g.DrawLine(p,6,9,12,9); }
                    else if(glyph==2) { for(int x=1;x<=10;x+=9) for(int y=1;y<=10;y+=9)g.DrawRectangle(p,x,y,6,6); }
                    else if(glyph==3) { g.DrawLine(p,5,2,5,14);g.DrawLines(p,new[]{new Point(1,10),new Point(5,14),new Point(9,10)});g.DrawLine(p,13,14,13,2);g.DrawLines(p,new[]{new Point(9,6),new Point(13,2),new Point(17,6)}); }
                    else { g.DrawRectangle(p,3,1,12,16); for(int y=5;y<=13;y+=4)g.DrawLine(p,6,y,12,y); }
                }
                g.Restore(state); if(Focused&&ShowFocusCues) ControlPaint.DrawFocusRectangle(g,new Rectangle(3,3,Width-6,Height-6),Surface,Rail);
            }
        }
        sealed class Plot:Control
        {
            readonly Queue<PointF> points=new Queue<PointF>();
            public Plot() { DoubleBuffered=true; SetStyle(ControlStyles.ResizeRedraw,true); }
            public void Reset() { points.Clear(); Invalidate(); }
            public void Add(double receive,double send) { points.Enqueue(new PointF((float)receive,(float)send)); if(points.Count>60)points.Dequeue(); Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias;
                var area=new Rectangle(12,9,Math.Max(2,Width-24),Math.Max(2,Height-34)); var history=points.ToArray();
                double max=Math.Max(8000,history.Select(x=>Math.Max(x.X,x.Y)).DefaultIfEmpty().Max());
                using(var pen=new Pen(Line)) for(int i=0;i<3;i++) { int y=area.Top+i*area.Height/2;g.DrawLine(pen,area.Left,y,area.Right,y); }
                Draw(false,Accent); Draw(true,Copper);
                TextRenderer.DrawText(g,"آخر 60 ثانية",Font,new Rectangle(10,Height-22,Width-20,19),Muted,TextFormatFlags.Right|TextFormatFlags.VerticalCenter|TextFormatFlags.RightToLeft);
                TextRenderer.DrawText(g,FormatSpeed(max),Font,new Rectangle(11,Height-22,Width-20,19),Muted,TextFormatFlags.Left|TextFormatFlags.VerticalCenter);
                void Draw(bool send,Color color)
                {
                    if(history.Length<2) return;
                    using(var p=new Pen(color,2) { DashStyle=send?DashStyle.Dash:DashStyle.Solid })
                    {
                        var line=history.Select((x,i)=>new PointF(area.Right-(history.Length-1-i)*area.Width/59f,area.Bottom-(float)((send?x.Y:x.X)/max*area.Height))).ToArray();
                        g.DrawLines(p,line);
                    }
                }
            }
        }
    }
}
