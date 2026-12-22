using static AnirPC.I18n;
using static AnirPC.I18n;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AnirPC
{
    sealed class Dashboard : Form
    {
        static Color Palette(int light,int dark) { int v=Preferences.Dark?dark:light; return Color.FromArgb(v>>16,(v>>8)&255,v&255); }
        static Color Ground=>Palette(0xF5F4EF,0x151B19); static Color Surface=>Palette(0xFFFFFF,0x202925); static Color Ink=>Palette(0x1A2422,0xE9F0EB); static Color Muted=>Palette(0x4D5C55,0xB4C5BA);
        static Color Rail=>Palette(0x192A26,0x101A16); static Color RailHover=>Palette(0x2E453E,0x27382E); static Color RailActive=>Palette(0x385348,0x31483A); static Color Line=>Palette(0xDCE1DB,0x43534B);
        static Color Accent=>Palette(0x1A654B,0x2E765A); static Color Light=>Palette(0xE9F4ED,0x2C4036); static Color Copper=>Palette(0xA45525,0xF7B37E); static Color Danger=>Palette(0x932A26,0xFFA595);
        static Color White=>Color.White; static Color HeadFill=>Palette(0xEAEDE8,0x29362E); static Color Alternate=>Palette(0xFAFBF9,0x242F29);
        static Color GreenText=>Palette(0x1A654B,0x9EE4BD);
        static RightToLeft Direction=>Preferences.Arabic?RightToLeft.Yes:RightToLeft.No;
        readonly bool elevated;
        readonly AppIcons icons=new AppIcons();
        readonly string startupMessage;
        public bool ReopenRequested {get;private set;}
        readonly Font normal=new Font("Tahoma",9.5f), small=new Font("Tahoma",8.5f), strong=new Font("Tahoma",9.5f,FontStyle.Bold), heading=new Font("Tahoma",24,FontStyle.Bold);
        readonly Panel view=new Panel { Dock=DockStyle.Fill, BackColor=Ground };
        readonly Label status;
        readonly ProcessControl control=new ProcessControl();
        readonly Timer networkTimer=new Timer { Interval=1000 };
        readonly Dictionary<int, RailButton> navigation=new Dictionary<int, RailButton>();
        readonly string[] titles={Tr("العمليات"), Tr("حظر التطبيقات"), Tr("التطبيقات"), Tr("سرعة الشبكة"), Tr("سجل الجلسة"), Tr("الإعدادات")};
        readonly string[] descriptions={Tr("شوف إيه اللي شغّال في الخلفية، وتحكّم في عمليات حسابك."),Tr("امنع الإرسال والاستقبال لملف تشغيل محدد، وافتحه تاني وقت ما تحب."),Tr("أزل برامج سطح المكتب أو تطبيقات ويندوز اللي يسمح بإزالتها."),Tr("تابع سرعة كارت الشبكة، وحدد سقف التنزيل وسقف الإرسال كل واحد لوحده."),Tr("اللي حصل من وقت ما فتحت البرنامج. السجل على جهازك بس."), Tr("اختار اللغة والمظهر.")};
        readonly List<string> audit=new List<string>();
        int section=-1;
        bool busy;
        DataGridView grid;
        TextBox search;
        List<ProcRow> processes=new List<ProcRow>();
        List<CatalogRow> blocks=new List<CatalogRow>();
        List<InstalledRow> installed=new List<InstalledRow>();
        CheckBox allUsers;
        ComboBox appType, adapters;
        Button stop, pause, resume, block, unblock, remove, enforce, selectAll, clearSel;
        Label rx, tx, linkStatus;
        TextBox log;
        Plot plot;
        double lastSample;
        long lastRx, lastTx;
        string lastAdapter;
        readonly Stopwatch clock=Stopwatch.StartNew();
        readonly bool preview;

        public Dashboard(bool previewMode=false,bool admin=true,string startup=null)
        {
            preview=previewMode; elevated=admin; startupMessage=startup;
            Text=Tr("ANIR PC | لوحة التحكم");
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Font=normal; BackColor=Ground;
            AutoScaleDimensions=new SizeF(96,96); AutoScaleMode=AutoScaleMode.Dpi;
            MinimumSize=new Size(885,655); Size=new Size(1175,810);
            StartPosition=FormStartPosition.CenterScreen;
            var footer=new Panel { Dock=DockStyle.Bottom, Height=38, BackColor=Surface, Padding=new Padding(17,0,17,0) };
            status=LabelOf(Tr("التغييرات بتتم على جهازك بس."),small,Muted); status.Dock=DockStyle.Fill;
            var parts=ProductVersion.Split('+')[0].Split('.'); var version=LabelOf("ANIR PC  /  "+parts[0]+"."+parts[1]+"."+(parts.Length>2?parts[2]:"0"),small,Muted,false); version.Dock=Preferences.Arabic?DockStyle.Left:DockStyle.Right; version.Width=185;
            footer.Controls.Add(status); footer.Controls.Add(version);
            Controls.Add(view); Controls.Add(BuildRail()); Controls.Add(footer);
            if(!elevated) Controls.Add(BuildAccessBanner());
            networkTimer.Tick+=(s,e)=>Sample();
            if (!preview) networkTimer.Start();
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e); int dark=Preferences.Dark?1:0;
            try { if(DwmSetWindowAttribute(Handle,20,ref dark,4)!=0) DwmSetWindowAttribute(Handle,19,ref dark,4); } catch { }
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
            networkTimer.Stop(); control.Dispose(); base.OnFormClosing(e);
        }
        protected override void Dispose(bool disposing) { if(disposing) { icons.Dispose(); networkTimer.Dispose(); } base.Dispose(disposing); }
        Panel BuildAccessBanner()
        {
            var band=new Panel { Dock=DockStyle.Top, Height=47, BackColor=Palette(0xFAE8E5,0x502925), Padding=new Padding(10,3,10,3) };
            var note=LabelOf(Tr("عرض فقط: صلاحيات المسؤول مش مفعّلة"),strong,Danger);
            var give=ButtonOf(Tr("إعادة التشغيل كمسؤول"),()=>
            {
                var failure=Elevation.Request();
                if(failure==null) Close(); else { status.Text=failure; Audit(failure); }
                return Task.CompletedTask;
            },174);
            give.Dock=Preferences.Arabic?DockStyle.Left:DockStyle.Right;
            if(!string.IsNullOrEmpty(startupMessage)) status.Text=startupMessage;
            band.Controls.Add(note); band.Controls.Add(give); return band;
        }
        Panel BuildRail()
        {
            var rail=new Panel { Dock=Preferences.Arabic?DockStyle.Right:DockStyle.Left, Width=Preferences.Arabic?210:236, BackColor=Rail, Padding=new Padding(12,0,12,0) };
            var stack=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=9, Margin=Padding.Empty, Padding=Padding.Empty, BackColor=Rail };
            stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            foreach (int height in new[]{105,47,47,47,47,47,47}) stack.RowStyles.Add(new RowStyle(SizeType.Absolute,height));
            stack.RowStyles.Add(new RowStyle(SizeType.Percent,100)); stack.RowStyles.Add(new RowStyle(SizeType.Absolute,63));
            var logo=new Panel { Dock=DockStyle.Fill, Margin=new Padding(12,15,12,12) };
            var stamp=new PictureBox { Dock=DockStyle.Right, Width=42, Image=Icon.ToBitmap(), SizeMode=PictureBoxSizeMode.Zoom, TabStop=false };
            var brand=LabelOf("ANIR  PC",new Font("Segoe UI",14.5f,FontStyle.Bold),White,false); brand.TextAlign=ContentAlignment.MiddleRight; brand.Dock=DockStyle.Fill;
            logo.Controls.Add(brand); logo.Controls.Add(stamp); stack.Controls.Add(logo,0,0);
            for (int i=0;i<titles.Length;i++)
            {
                int id=i;
                var nav=new RailButton(id) { Text=titles[i], AccessibleName=titles[i], Dock=DockStyle.Fill, Margin=new Padding(0,3,0,3), Font=strong, ForeColor=White };
                nav.Click+=async (s,e)=>await Open(id); navigation.Add(i,nav); stack.Controls.Add(nav,0,i+1);
            }
            var note=LabelOf(elevated?Tr("صلاحيات المسؤول مفعّلة"):Tr("صلاحيات المسؤول مش مفعّلة"),small,elevated?Color.FromArgb(206,224,213):Color.FromArgb(255,168,160)); note.Dock=DockStyle.Fill;
            stack.Controls.Add(note,0,8); rail.Controls.Add(stack); return rail;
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
            var body=id<=2 ? BuildTable(id) : id==3 ? BuildNetwork() : id==4 ? BuildAudit() : BuildSettings();
            page.Controls.Add(body,0,1); view.Controls.Add(page); view.ResumeLayout();
            if (id<=2 && !preview) await RefreshTable();
            if (id<=2 && preview) { LoadPreviewRows(id); Populate(); }
            if (id==3 && !preview) await CheckLegacy();
        }
        Label LabelOf(string text,Font font,Color color,bool rtl=true)
        {
            return new Label { Text=text, Font=font, ForeColor=color, RightToLeft=rtl?Direction:RightToLeft.No,
                TextAlign=ContentAlignment.MiddleLeft, Dock=DockStyle.Fill, Margin=Padding.Empty, AutoEllipsis=true, UseMnemonic=false };
        }
        Button ButtonOf(string text,Func<Task> work, int width=100,bool primary=false,bool destructive=false)
        {
            var b=new ActionButton { Text=text, AccessibleName=text, Width=width, Height=35, Font=strong, FlatStyle=FlatStyle.Flat,
                BackColor=primary?Accent:Surface, ForeColor=primary?White:destructive?Danger:Ink,
                UseVisualStyleBackColor=false, RightToLeft=Direction, Margin=new Padding(5,3,0,3), UseMnemonic=false };
            b.FlatAppearance.BorderColor=primary?Accent:Line;
            b.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(20,83,61):Light;
            b.Click+=async (s,e)=> { if (!busy) await work(); };
            return b;
        }
        sealed class ActionButton : Button
        {
            protected override void OnPaint(PaintEventArgs e)
            {
                if(Enabled) { base.OnPaint(e); return; }
                e.Graphics.Clear(Surface);
                using(var p=new Pen(Line)) e.Graphics.DrawRectangle(p,0,0,Width-1,Height-1);
                TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,Muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            }
        }
        FlowLayoutPanel Bar()
        {
            return new FlowLayoutPanel { FlowDirection=Preferences.Arabic?FlowDirection.RightToLeft:FlowDirection.LeftToRight, WrapContents=false, Height=46, Dock=DockStyle.Fill, Margin=Padding.Empty, Padding=new Padding(0,2,0,0) };
        }
        Control BuildTable(int id)
        {
            var table=new TableLayoutPanel { Dock=DockStyle.Fill, RowCount=4, ColumnCount=1, Margin=Padding.Empty };
            table.RowStyles.Add(new RowStyle(SizeType.Absolute,46)); table.RowStyles.Add(new RowStyle(SizeType.Absolute,47));
            table.RowStyles.Add(new RowStyle(SizeType.Percent,100)); table.RowStyles.Add(new RowStyle(SizeType.Absolute,43));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            var filters=Bar(); var actions=Bar();
            var searchLabel=LabelOf(Tr("بحث"),strong,Ink); searchLabel.Dock=DockStyle.None; searchLabel.AutoSize=true; searchLabel.MinimumSize=new Size(38,35); searchLabel.Margin=new Padding(5,10,4,3);
            search=new TextBox { AccessibleName=Tr("بحث"), RightToLeft=Direction, Width=id==2?189:222, BorderStyle=BorderStyle.FixedSingle, Margin=new Padding(8,9,4,1), Font=normal, BackColor=Surface, ForeColor=Ink };
            search.TextChanged+=(s,e)=>Populate();
            filters.Controls.Add(searchLabel); filters.Controls.Add(search); filters.Controls.Add(ButtonOf(Tr("تحديث"),RefreshTable,73));
            if (id==0)
            {
                stop=ButtonOf(Tr("إنهاء العملية"),()=>ProcessAction(0),112,destructive:true); pause=ButtonOf(Tr("تعليق"),()=>ProcessAction(1),81); resume=ButtonOf(Tr("استئناف"),()=>ProcessAction(2),86);
                actions.Controls.Add(pause); actions.Controls.Add(resume); actions.Controls.Add(stop);
                block=ButtonOf(Tr("حظر النت"),BlockProcess,100); actions.Controls.Add(block);
                AddSelectionButtons(filters,actions);
            }
            else if (id==1)
            {
                enforce=ButtonOf(Tr("حظر المحدد"),BlockSelected,114,true); actions.Controls.Add(enforce);
                unblock=ButtonOf(Tr("إلغاء الحظر"),Unblock,110); actions.Controls.Add(unblock);
                var pick=ButtonOf(Tr("اختيار ملف تشغيل"),PickBlock,143); pick.Enabled=elevated; actions.Controls.Add(pick);
                AddSelectionButtons(filters,actions);
            }
            else
            {
                appType=NewCombo(Tr("نوع التطبيقات"),141); appType.Items.AddRange(new object[]{Tr("برامج سطح المكتب"), Tr("تطبيقات ويندوز")}); appType.SelectedIndex=0;
                allUsers=new CheckBox { Text=Tr("كل الحسابات"), AccessibleName=Tr("عرض تطبيقات كل الحسابات"), RightToLeft=Direction, AutoSize=true, Enabled=elevated, ForeColor=Ink, Margin=new Padding(7,11,3,0), Visible=false };
                filters.Controls.Add(appType); filters.Controls.Add(allUsers);
                appType.SelectedIndexChanged+=async (s,e)=> { allUsers.Visible=appType.SelectedIndex==1; if(!preview) await RefreshTable(); };
                allUsers.CheckedChanged+=async (s,e)=> { if(!preview) await RefreshTable(); };
                remove=ButtonOf(Tr("إزالة التطبيق المحدد"),RemoveApp,158,destructive:true); actions.Controls.Add(remove);
                actions.Controls.Add(ButtonOf(Tr("إعدادات ويندوز"),()=>Run(()=>{Installed.OpenSettings();return Tr("فتحت إعدادات التطبيقات.");}),129));
            }
            grid=NewGrid();
            grid.Columns.Add(new DataGridViewImageColumn {HeaderText="",Width=37,MinimumWidth=37,AutoSizeMode=DataGridViewAutoSizeColumnMode.None,ImageLayout=DataGridViewImageCellLayout.Zoom});
            grid.CellFormatting+=(sender,e)=> { if(e.ColumnIndex==0&&e.RowIndex>=0) { var item=grid.Rows[e.RowIndex].Tag; e.Value=icons.Get(item is ProcRow p?p.Path:item is CatalogRow c?c.Icon:item is InstalledRow r?r.IconLocation:null); e.FormattingApplied=true; } };
            if(id==0) { Column(Tr("العملية"),28); Column(Tr("المعرّف"),11); Column(Tr("النوع"),24); Column(Tr("الحالة"),23); }
            if(id==1) { Column(Tr("التطبيق"),37); Column(Tr("المصدر"),25); Column(Tr("حالة الاتصال"),38); }
            if(id==2) { Column(Tr("التطبيق"),46); Column(Tr("النوع"),13); Column(Tr("الإصدار"),19); Column(Tr("الحالة"),22); }
            grid.SelectionChanged+=(s,e)=>SelectionState();
            table.Controls.Add(filters,0,0); table.Controls.Add(actions,0,1); table.Controls.Add(grid,0,2);
            var help=id==0?Tr("التعليق مؤقت. البرنامج يحاول يستأنف العمليات اللي علّقها لما تقفله."):id==1?Tr("البرامج والعمليات وحزم ويندوز في قائمة واحدة. بعض مكوّنات النظام مشتركة ومحمية."):Tr("إزالة حزمة ممكن تمسح بياناتها. مكوّنات النظام المحمية مش قابلة للإزالة هنا.");
            table.Controls.Add(LabelOf(help,small,Muted),0,3); SelectionState(); return table;
        }
        DataGridView NewGrid()
        {
            var g=new DataGridView { Dock=DockStyle.Fill, Margin=Padding.Empty, RightToLeft=Direction, ReadOnly=true, RowHeadersVisible=false, ShowCellToolTips=true,
                AllowUserToAddRows=false, AllowUserToDeleteRows=false, AllowUserToResizeRows=false, AllowUserToOrderColumns=false, BorderStyle=BorderStyle.FixedSingle,
                SelectionMode=DataGridViewSelectionMode.FullRowSelect, MultiSelect=true, AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill, EnableHeadersVisualStyles=false,
                BackgroundColor=Surface, GridColor=Line, CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal, ScrollBars=ScrollBars.Vertical,
                ColumnHeadersHeight=39, ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing, AccessibleName=Tr("النتائج") };
            g.RowTemplate.Height=33;
            g.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle { BackColor=HeadFill, ForeColor=Ink, Font=strong, Alignment=DataGridViewContentAlignment.MiddleLeft, Padding=new Padding(6,0,6,0) };
            g.DefaultCellStyle=new DataGridViewCellStyle { BackColor=Surface, ForeColor=Ink, Font=normal, SelectionBackColor=Light, SelectionForeColor=Ink, Alignment=DataGridViewContentAlignment.MiddleLeft, Padding=new Padding(6,0,6,0), WrapMode=DataGridViewTriState.False };
            g.AlternatingRowsDefaultCellStyle.BackColor=Alternate; return g;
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
                else if(section==1) blocks=AppCatalog.Load(control.Scan(),elevated);
                else { installed=packaged?Installed.Apps(machineScope&&elevated):Installed.Desktop(); if(packaged) { AppCatalog.SetStartData(installed); foreach(var a in installed) a.IconLocation=AppCatalog.AppIcon(a); } }
                return section==0?Tr("العمليات: ")+processes.Count:section==1?Tr("التطبيقات في قائمة الشبكة: ")+blocks.Count+Tr(" | محظورة: ")+blocks.Count(r=>r.Directions>0):Tr("التطبيقات: ")+installed.Count;
            },Populate,false);
        }
        void LoadPreviewRows(int id)
        {
            if(id==0) processes=control.Scan();
            if(id==1) { try { blocks=AppCatalog.Load(control.Scan(),elevated); } catch { } }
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
                var row=grid.Rows[grid.Rows.Add(null,DisplayName(r.Name),r.Pid,r.SessionKind,control.IsPaused(r.Pid)?Tr("معلّقة"):r.Manage?(elevated?Tr("شغّالة"):Tr("عرض فقط: يحتاج مسؤول")):r.State)]; row.Tag=r; row.Cells[1].ToolTipText=r.Path;
            }
            if(section==1) foreach(var r in blocks.Where(r=>Match(r.Name,r.Path,r.Family,r.Kind)))
            {
                var state=r.Directions==3?Tr("محظور في الاتجاهين"):r.Directions>0?Tr("حظر جزئي"):r.CanBlock?Tr("مفيش حظر من البرنامج"):r.Family!=null||!string.IsNullOrWhiteSpace(r.Path)?Tr("محمي أو غير مدعوم"):Tr("محتاج تختار ملف تشغيل");
                var row=grid.Rows[grid.Rows.Add(null,DisplayName(r.Name),r.Kind,state)]; row.Tag=r; row.Cells[1].ToolTipText=r.Path??r.Family;
            }
            if(section==2) foreach(var r in installed.Where(r=>Match(r.Name,r.FriendlyName,r.Kind,r.Detail)))
            {
                var row=grid.Rows[grid.Rows.Add(null,DisplayName(r.FriendlyName??r.Name),r.Kind=="MSIX"?Tr("حزمة ويندوز"):Ltr(r.Kind),Ltr(r.Detail),r.Protected?Tr("محمية"):string.IsNullOrWhiteSpace(r.Command)&&r.Kind=="Win32"?Tr("من إعدادات ويندوز"):Tr("قابلة للإزالة"))]; row.Tag=r; row.Cells[1].ToolTipText=r.Id;
            }
            grid.ClearSelection(); grid.CurrentCell=null;
            if(selected!=null) foreach(DataGridViewRow row in grid.Rows)
            {
                bool same = selected is ProcRow a && row.Tag is ProcRow b && a.Pid==b.Pid && a.Start==b.Start ||
                    selected is CatalogRow c && row.Tag is CatalogRow d && c.Path==d.Path && c.Family==d.Family && c.Name==d.Name || selected is InstalledRow x && row.Tag is InstalledRow y && x.Id==y.Id && x.Kind==y.Kind;
                if(same) { grid.CurrentCell=row.Cells[0]; row.Selected=true; break; }
            }
            grid.ResumeLayout(); SelectionState();
        }
        T Selected<T>() where T:class => grid?.CurrentRow?.Tag as T;
        List<T> SelectedMany<T>() where T:class => grid==null?new List<T>():grid.SelectedRows.Cast<DataGridViewRow>().Select(r=>r.Tag as T).Where(x=>x!=null).ToList();
        void AddSelectionButtons(FlowLayoutPanel filters,FlowLayoutPanel actions)
        {
            selectAll=ButtonOf(Tr("تحديد الكل"),()=>{SelectVisible();return Task.CompletedTask;},96); filters.Controls.Add(selectAll);
            clearSel=ButtonOf(Tr("إلغاء التحديد"),()=>{grid?.ClearSelection();SelectionState();return Task.CompletedTask;},104); filters.Controls.Add(clearSel);
        }
        void SelectVisible()
        {
            if(grid==null||busy) return;
            grid.ClearSelection();
            foreach(DataGridViewRow row in grid.Rows) if(row.Visible) row.Selected=true;
            SelectionState();
        }
        void SelectionState()
        {
            if(busy) return;
            if(section==0)
            {
                var rows=SelectedMany<ProcRow>(); var ready=Batch.PlanProcesses(rows,elevated);
                bool anyPaused=ready.Any(r=>control.IsPaused(r.Pid));
                if(stop!=null) stop.Enabled=ready.Count>0;
                if(pause!=null) pause.Enabled=ready.Count>0;
                if(resume!=null) resume.Enabled=anyPaused;
                if(block!=null) block.Enabled=elevated&&rows.Any(r=>AppPath.Blockable(r.Path)&&File.Exists(r.Path));
                if(stop!=null) stop.Text=Counted(Tr("إنهاء العملية"),ready.Count);
                if(pause!=null) pause.Text=Counted(Tr("تعليق"),ready.Count);
                if(resume!=null) resume.Text=Counted(Tr("استئناف"),ready.Count);
            }
            if(section==1 && unblock!=null)
            {
                var rows=SelectedMany<CatalogRow>();
                var toBlock=Batch.PlanBlock(rows); var toUnblock=Batch.PlanUnblock(rows);
                unblock.Enabled=elevated&&toUnblock.Eligible.Count>0;
                enforce.Enabled=elevated&&toBlock.Eligible.Count>0;
                enforce.Text=Counted(Tr("حظر المحدد"),toBlock.Eligible.Count);
                unblock.Text=Counted(Tr("إلغاء الحظر"),toUnblock.Eligible.Count);
            }
            if(section==2 && remove!=null) { var r=Selected<InstalledRow>(); remove.Enabled=elevated&&r!=null&&!r.Protected&&(r.Kind!="Win32"||!string.IsNullOrWhiteSpace(r.Command)); }
        }
        static string Counted(string label,int count)=>count>1?label+" ("+count+")":label;
        async Task ProcessAction(int action)
        {
            var rows=SelectedMany<ProcRow>(); if(!elevated||rows.Count==0) return;
            var ready=Batch.PlanProcesses(rows,elevated);
            int skipped=rows.Count-ready.Count;
            if(ready.Count==0) { status.Text=Tr("مفيش عنصر قابل للتنفيذ في التحديد."); return; }
            string title=action==0?Tr("إنهاء العملية"):action==1?Tr("تعليق العملية"):Tr("استئناف العملية");
            string body=ready.Count==1?ready[0].Name+"  ("+ready[0].Pid+")  "+Tr(action==0?"لو فيه شغل مش محفوظ، ممكن يضيع.":action==1?Tr("التطبيق هيتوقف عن الاستجابة لحد ما تضغط استئناف."):Tr("هيرجع يشتغل عادي.")):
                string.Format(Tr("هيتم تنفيذ الأمر على {0} عملية. {1} عملية محمية أو خارج جلستك هتتخطى."),ready.Count,skipped);
            if(action!=2&&!Confirm(title,ready.Count==1?ready[0].Name+"  ("+ready[0].Pid+")":Tr("العمليات المحددة"),body,action==0?Tr("إنهاء"):Tr("تعليق"),action==0)) return;
            await Run(()=>
            {
                int done=0,failed=0;
                foreach(var row in ready)
                {
                    try { if(action==0) control.Kill(row); else if(action==1) control.Pause(row); else control.Resume(row); done++; }
                    catch(Exception) { failed++; }
                }
                return string.Format(Tr("اتنفذ على {0} من {1}. فشل {2}. اتخطى {3} محمي."),done,rows.Count,failed,skipped);
            },null,true);
            await RefreshTable();
        }
        async Task BlockProcess()
        {
            var rows=SelectedMany<ProcRow>().Where(r=>AppPath.Blockable(r.Path)&&File.Exists(r.Path)).ToList();
            if(!elevated||rows.Count==0) return;
            var paths=rows.Select(r=>r.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if(!Confirm(Tr("حظر اتصال التطبيق"),paths.Count==1?paths[0]:Tr("العمليات المحددة"),
                string.Format(Tr("هيتم حظر {0} ملف تشغيل في الاتجاهين. الحظر بيفضل بعد إعادة التشغيل وتقدر تلغيه من شاشة حظر التطبيقات."),paths.Count),Tr("حظر"))) return;
            await Run(()=>
            {
                int done=0,failed=0;
                foreach(var path in paths) { try { Firewall.Set(path,true); done++; } catch(Exception) { failed++; } }
                return string.Format(Tr("اتحفظ حظر {0} ملف. فشل {1}."),done,failed);
            },null,true);
            if(section==1) await RefreshTable();
        }
        async Task BlockSelected()
        {
            var rows=SelectedMany<CatalogRow>(); if(!elevated||rows.Count==0) return;
            var plan=Batch.PlanBlock(rows);
            if(plan.Eligible.Count==0)
            {
                if(rows.Count==1&&string.IsNullOrWhiteSpace(rows[0].Path)&&rows[0].Family==null) { await PickBlock(); return; }
                status.Text=plan.Already>0?Tr("كل التحديد محظور بالفعل."):Tr("مفيش عنصر قابل للتنفيذ في التحديد.");
                return;
            }
            string title=plan.Eligible.Count==1?Tr("حظر اتصال التطبيق"):Tr("حظر التطبيقات المحددة");
            string body=plan.Eligible.Count==1?plan.Eligible[0].Name+"  "+Tr("القاعدة هتفضل بعد إعادة التشغيل. إلغاء الحظر متاح من نفس القائمة."):
                string.Format(Tr("هيتم حظر {0} تطبيق في الاتجاهين. {1} عنصر محمي أو غير مدعوم هيتخطى، و{2} محظور بالفعل."),plan.Eligible.Count,plan.Skipped,plan.Already);
            if(!Confirm(title,plan.Eligible.Count==1?plan.Eligible[0].Name:Tr("التطبيقات المحددة"),body,Tr("حظر"))) return;
            await Run(()=>
            {
                int done=0,failed=0;
                foreach(var row in plan.Eligible)
                {
                    try { if(row.Sid!=null) PackageFirewall.Set(row.Sid,true); else Firewall.Set(row.Path,true); done++; }
                    catch(Exception) { failed++; }
                }
                return string.Format(Tr("اتحفظ الحظر لـ {0} من {1}. فشل {2}. اتخطى {3} محمي أو غير مدعوم."),done,rows.Count,failed,plan.Skipped);
            },null,true);
            await RefreshTable();
        }
        async Task PickBlock()
        {
            using(var dialog=new OpenFileDialog { Title=Tr("اختار ملف تشغيل التطبيق"), Filter=Tr("ملفات تشغيل Windows (*.exe)|*.exe"), CheckFileExists=true, Multiselect=false, RestoreDirectory=true })
                if(dialog.ShowDialog(this)==DialogResult.OK) await BlockPath(dialog.FileName);
        }
        async Task BlockPath(string path)
        {
            if(!Confirm(Tr("حظر اتصال التطبيق"),path,Tr("الحظر دائم وبيشمل الشبكة المحلية والإنترنت للملف ده. تقدر تلغيه من شاشة حظر التطبيقات."),Tr("حظر"))) return;
            await Run(()=> { Firewall.Set(path,true); return Tr("اتحفظت قاعدتا منع الإرسال والاستقبال: ")+Path.GetFileName(path); },null,true);
            if(section==1) await RefreshTable();
        }
        async Task Unblock()
        {
            var rows=SelectedMany<CatalogRow>(); if(!elevated||rows.Count==0) return;
            var plan=Batch.PlanUnblock(rows);
            if(plan.Eligible.Count==0) { status.Text=Tr("مفيش حظر من البرنامج على التحديد."); return; }
            string body=plan.Eligible.Count==1?plan.Eligible[0].Name:string.Format(Tr("هيتم إلغاء حظر {0} تطبيق. قواعد ANIR PC فقط هي اللي هتتشال."),plan.Eligible.Count);
            if(!Confirm(Tr("إلغاء حظر التطبيقات المحددة"),plan.Eligible.Count==1?plan.Eligible[0].Name:Tr("التطبيقات المحددة"),body,Tr("إلغاء الحظر"))) return;
            await Run(()=>
            {
                int done=0,failed=0;
                foreach(var row in plan.Eligible)
                {
                    try { if(row.Sid!=null) PackageFirewall.Set(row.Sid,false); else Firewall.Set(row.Path,false); done++; }
                    catch(Exception) { failed++; }
                }
                return string.Format(Tr("اتشال الحظر عن {0} من {1}. فشل {2}."),done,plan.Eligible.Count,failed);
            },null,true);
            await RefreshTable();
        }
        async Task RemoveApp()
        {
            var r=Selected<InstalledRow>(); if(!elevated||r==null||r.Protected) return;
            bool all=allUsers.Visible&&allUsers.Checked;
            string scope=r.Kind=="MSIX"?(all?Tr("الإزالة من كل الحسابات الحالية. البيانات والإعدادات ممكن تضيع. الحزم الأساسية تفضل محمية."):Tr("الإزالة من الحساب اللي بيشغّل البرنامج. ممكن تفقد بيانات التطبيق.")):Tr("هيفتح برنامج الإزالة الخاص بالتطبيق. كمل منه؛ مفيش حذف ملفات يدوي.");
            if(!Confirm(Tr("إزالة التطبيق"),r.Name,scope,r.Kind=="MSIX"?Tr("إزالة"):Tr("فتح أداة الإزالة"),true,r.Kind=="MSIX")) return;
            if(r.Kind=="MSIX")
            {
                await Run(()=>{Installed.RemovePackage(r,all); return Tr("اتشالت الحزمة: ")+r.Name;},null,true); await RefreshTable();
            }
            else await Run(()=> { Installed.StartDesktop(r); return Tr("اتطلب فتح أداة الإزالة لـ ")+r.Name+Tr(". كمل فيها وبعدين حدّث القائمة."); },null,true,true);
        }
        bool Confirm(string title,string item,string body,string label,bool destructive=false,bool typed=false)
        {
            using(var dialog=new Form { Text=title, FormBorderStyle=FormBorderStyle.FixedDialog, MaximizeBox=false, MinimizeBox=false, ShowInTaskbar=false,
                StartPosition=FormStartPosition.CenterParent, ClientSize=new Size(500,typed?260:211), BackColor=Surface, Font=normal, RightToLeft=Direction, Icon=Icon })
            {
                var layout=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=typed?5:4, Padding=new Padding(17,12,17,9) };
                foreach(int h in new[]{37,42,57}) layout.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
                if(typed) layout.RowStyles.Add(new RowStyle(SizeType.Absolute,47));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
                layout.Controls.Add(LabelOf(title,heading,destructive?Danger:Ink),0,0); layout.Controls.Add(LabelOf(item,strong,Ink),0,1);
                var explanation=LabelOf(body,normal,Muted); explanation.AutoEllipsis=false; layout.Controls.Add(explanation,0,2);
                var actions=Bar(); var cancel=ButtonOf(Tr("رجوع"),()=>Task.CompletedTask,81); cancel.DialogResult=DialogResult.Cancel;
                var yes=ButtonOf(label,()=>Task.CompletedTask,label.Length>10?137:92,!destructive,destructive); yes.DialogResult=DialogResult.OK;
                if(typed)
                {
                    var verification=Bar(); verification.Controls.Add(LabelOf(Tr("اكتب «إزالة» للتأكيد:"),strong,Ink)); verification.Controls[0].Dock=DockStyle.None; verification.Controls[0].Size=new Size(160,32);
                    var check=new TextBox { AccessibleName=Tr("اكتب إزالة للتأكيد"), Width=157, RightToLeft=Direction, Margin=new Padding(4,6,0,0), BackColor=Surface, ForeColor=Ink };
                    yes.Enabled=false; check.TextChanged+=(s,e)=>yes.Enabled=string.Equals(check.Text.Trim(),Tr("إزالة"),StringComparison.OrdinalIgnoreCase); verification.Controls.Add(check); layout.Controls.Add(verification,0,3);
                }
                actions.Controls.Add(cancel); actions.Controls.Add(yes); layout.Controls.Add(actions,0,typed?4:3); dialog.Controls.Add(layout);
                dialog.CancelButton=cancel; dialog.Shown+=(s,e)=>cancel.Focus(); return dialog.ShowDialog(this)==DialogResult.OK;
            }
        }
        NumericUpDown downloadChoice, uploadChoice;
        Label downloadStatus, uploadStatus, serviceStatus, delivered, sent;
        long legacyUpload;
        long lastDelivered,lastSent;
        double meterAt;
        bool healthReading;
        LimitState meters=new LimitState();
        ComboBox NewCombo(string name,int width)=>new ComboBox { AccessibleName=name, Width=width, DropDownStyle=ComboBoxStyle.DropDownList, RightToLeft=Direction, Font=normal, IntegralHeight=true, Margin=new Padding(5,8,0,1), BackColor=Surface,ForeColor=Ink,FlatStyle=FlatStyle.Flat };
        Label ActionLabel(string text,int width)
        {
            var b=LabelOf(text,strong,Ink); b.AutoSize=true; b.MaximumSize=new Size(Math.Max(width,TextRenderer.MeasureText(text,strong).Width+16),35); b.MinimumSize=new Size(0,35); b.Margin=new Padding(4,10,8,0); return b;
        }
        Control BuildNetwork()
        {
            var p=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=9, Margin=Padding.Empty };
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            p.RowStyles.Add(new RowStyle(SizeType.Absolute,45)); p.RowStyles.Add(new RowStyle(SizeType.Absolute,91)); p.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            foreach(int h in new[]{28,41,25,41,25,34}) p.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
            var nic=Bar(); adapters=NewCombo(Tr("كارت الشبكة"),174);
            nic.Controls.Add(ActionLabel(Tr("كارت الشبكة"),98)); nic.Controls.Add(adapters);
            nic.Controls.Add(ButtonOf(Tr("تحديث الكروت"),()=>{LoadAdapters();return Task.CompletedTask;},109));
            linkStatus=LabelOf("",small,Muted); linkStatus.Dock=DockStyle.None; linkStatus.Size=new Size(121,35); nic.Controls.Add(linkStatus);
            p.Controls.Add(nic,0,0);
            var cards=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=4, RowCount=1, Margin=new Padding(0,3,0,7) };
            for(int i=0;i<4;i++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,25));
            int C(int rtl)=>Preferences.Arabic?rtl:3-rtl;
            cards.Controls.Add(Metric(Tr("رفع بعد الحد"),Copper,out sent),C(0),0);
            cards.Controls.Add(Metric(Tr("تنزيل بعد الحد"),GreenText,out delivered),C(1),0);
            cards.Controls.Add(Metric(Tr("رفع الكارت"),Copper,out tx),C(2),0);
            cards.Controls.Add(Metric(Tr("تنزيل الكارت"),GreenText,out rx),C(3),0);
            p.Controls.Add(cards,0,1);
            plot=new Plot { Dock=DockStyle.Fill, AccessibleName=Tr("آخر 60 ثانية من الإرسال والاستقبال لكارت الشبكة"), Margin=new Padding(0,3,0,5), BackColor=Surface, ForeColor=Muted, Font=small };
            p.Controls.Add(plot,0,2);
            serviceStatus=LabelOf(Tr("جاري فحص خدمة تحديد السرعة."),strong,Muted); p.Controls.Add(serviceStatus,0,3);
            p.Controls.Add(RateControls(false,out downloadChoice),0,4);
            downloadStatus=LabelOf("",small,Muted); p.Controls.Add(downloadStatus,0,5);
            p.Controls.Add(RateControls(true,out uploadChoice),0,6);
            uploadStatus=LabelOf("",small,Muted); p.Controls.Add(uploadStatus,0,7);
            p.Controls.Add(LabelOf(Tr("عداد الكارت غير حدّ التطبيقات. مسارات خاصة زي بعض شبكات الخصوصية أو تعريفات الشبكة التانية ممكن تعدّي الحد."),small,Muted),0,8);
            adapters.SelectedIndexChanged+=(s,e)=>{ lastAdapter=null; lastSample=0; plot?.Reset(); Sample(); };
            LoadAdapters(); networkTimer.Start();
            SetLimitStates(meters,true);
            return p;
        }
        Control RateControls(bool up,out NumericUpDown choice)
        {
            var row=Bar();
            var number=new NumericUpDown { Minimum=100, Maximum=30000, Value=1000, Increment=100, DecimalPlaces=0, ThousandsSeparator=false, Width=87,
                AccessibleName=Tr("الحد بالكيلوبايت في الثانية من 100 إلى 30000"), RightToLeft=RightToLeft.No, Margin=new Padding(4,8,0,0), BackColor=Surface,ForeColor=Ink, Enabled=elevated };
            choice=number;
            row.Controls.Add(ActionLabel(up?Tr("حد الإرسال"):Tr("حد التنزيل"),109)); row.Controls.Add(number); row.Controls.Add(ActionLabel(Tr("كيلوبايت/ث"),83));
            var apply=ButtonOf(Tr("تطبيق"),()=>ApplyLimit(up,(long)number.Value*8000),73,true); apply.Enabled=elevated; row.Controls.Add(apply);
            var reset=ButtonOf(Tr("بلا حد"),()=>ApplyLimit(up,0),74); reset.Enabled=elevated; row.Controls.Add(reset);
            return row;
        }
        Control Metric(string title,Color color,out Label value)
        {
            var box=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=2, BackColor=Surface, Padding=new Padding(11,3,11,4), Margin=new Padding(4,0,4,0) };
            box.RowStyles.Add(new RowStyle(SizeType.Absolute,24)); box.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            box.Controls.Add(LabelOf(title,small,Muted),0,0); value=LabelOf("—",new Font("Tahoma",13,FontStyle.Bold),color); box.Controls.Add(value,0,1); return box;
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
                else linkStatus.Text=Tr("مفيش كارت متاح");
                lastSample=0; lastAdapter=null;
            }
            catch(NetworkInformationException) { linkStatus.Text=Tr("ويندوز ما قرأش الكروت"); }
        }
        static string FormatSpeed(double bits)
        {
            double bytes=bits/8.0;
            if(bytes>=1000000) return (bytes/1000000).ToString("0.##",CultureInfo.InvariantCulture)+Tr(" ميجابايت/ث");
            if(bytes>=1000) return (bytes/1000).ToString("0.#",CultureInfo.InvariantCulture)+Tr(" كيلوبايت/ث");
            return bytes.ToString("0",CultureInfo.InvariantCulture)+Tr(" بايت/ث");
        }
        async void Sample()
        {
            if(section!=3||plot==null||plot.IsDisposed) return;
            try
            {
                var nic=(adapters?.SelectedItem as AdapterItem)?.Nic;
                var time=clock.Elapsed.TotalSeconds;
                if(nic==null) { linkStatus.Text=Tr("مفيش كارت متاح"); rx.Text=tx.Text="—"; }
                else
                {
                    var stats=nic.GetIPStatistics(); double elapsed=time-lastSample;
                    if(lastAdapter==nic.Id&&lastSample>0&&elapsed>0.25)
                    {
                        double receive=Math.Max(0,stats.BytesReceived-lastRx)*8/elapsed, transmit=Math.Max(0,stats.BytesSent-lastTx)*8/elapsed;
                        rx.Text=FormatSpeed(receive); tx.Text=FormatSpeed(transmit); plot.Add(receive,transmit);
                    }
                    lastRx=stats.BytesReceived; lastTx=stats.BytesSent; lastAdapter=nic.Id;
                    linkStatus.Text=Tr("عداد الكارت مباشر");
                }
                lastSample=time;
            }
            catch(NetworkInformationException) { rx.Text=tx.Text="—"; linkStatus.Text=Tr("عداد الكارت غير متاح"); lastSample=0; }
            if(healthReading) return;
            healthReading=true;
            try
            {
                var current=await Task.Run(()=>LimitService.Snapshot());
                if(section!=3||IsDisposed) return;
                var now=clock.Elapsed.TotalSeconds;
                var elapsed=now-meterAt;
                delivered.Text=current.Down==0?"—":meterAt>0&&elapsed>0&&current.RxBytes>=lastDelivered?FormatSpeed((current.RxBytes-lastDelivered)*8/elapsed):Tr("جاري القياس");
                sent.Text=current.Up==0?"—":meterAt>0&&elapsed>0&&current.TxBytes>=lastSent?FormatSpeed((current.TxBytes-lastSent)*8/elapsed):Tr("جاري القياس");
                lastDelivered=current.RxBytes; lastSent=current.TxBytes; meterAt=now;
                bool sync=meters.SavedDown!=current.SavedDown||meters.SavedUp!=current.SavedUp;
                meters=current; SetLimitStates(current,sync);
            }
            catch { }
            finally { healthReading=false; }
        }
        void SetLimitStates(LimitState s,bool sync)
        {
            if(serviceStatus==null||serviceStatus.IsDisposed) return;
            serviceStatus.ForeColor=s.Online?GreenText:Danger;
            serviceStatus.Text=s.Online?Tr("خدمة ANIR PC Network تعمل. التعريف: WinDivert."):Tr("خدمة ANIR PC Network مش متاحة؛ مفيش حد مؤكّد.");
            void Show(Label label,long saved,long active)
            {
                label.ForeColor=saved!=active||!s.Online&&saved>0?Danger:active>0?GreenText:Muted;
                label.Text=saved==0&&active==0?Tr("بلا حد محفوظ"):!s.Online||active!=saved?Tr("المحفوظ: ")+(saved==0?Tr("بلا حد"):FormatSpeed(saved))+Tr(" | الحالة: مش مطبّق"):Tr("مطبّق: ")+FormatSpeed(active)+Tr(" | محفوظ بعد إعادة التشغيل");
            }
            Show(downloadStatus,s.SavedDown,s.Down); Show(uploadStatus,s.SavedUp,s.Up);
            if(legacyUpload>0&&s.SavedUp==0) uploadStatus.Text+=Tr(" | سياسة رفع قديمة: ")+FormatSpeed(legacyUpload);
            if(sync)
            {
                if(s.SavedDown>0) downloadChoice.Value=Math.Min(30000,Math.Max(100,s.SavedDown/8000));
                if(s.SavedUp>0) uploadChoice.Value=Math.Min(30000,Math.Max(100,s.SavedUp/8000));
            }
        }
        async Task CheckLegacy()
        {
            if(!elevated) return;
            legacyUpload=await Task.Run(()=> { try { return Qos.Read(); } catch { return 0L; } });
        }
        async Task ApplyLimit(bool up,long bps)
        {
            if(!elevated) return;
            await Run(()=>
            {
                if(up&&legacyUpload>0) { Qos.Set(0); legacyUpload=0; }
                LimitService.Save(up,bps);
                try { LimitService.StartInstalled(); } catch(Exception ex) { throw new InvalidOperationException(Tr("القيمة محفوظة، لكن الخدمة ما اشتغلتش."),ex); }
                for(int i=0;i<5;i++)
                {
                    var snap=LimitService.Snapshot(); long active=up?snap.Up:snap.Down;
                    if(snap.Online&&active==bps) return bps==0?Tr("اتشال الحد."):Tr("الحد محفوظ ومطبّق: ")+FormatSpeed(bps);
                    System.Threading.Thread.Sleep(400);
                }
                var reason=LimitService.Failure(up);
                var code=Regex.Match(reason??"",@"\((\d{1,5})\)\.?$");
                throw new InvalidOperationException(Tr("القيمة محفوظة، لكن الحد مش مطبّق.")+(code.Success?" "+Tr("ويندوز رفض تحميل التعريف.")+" ("+code.Groups[1].Value+")":""));
            },()=>Sample(),true);
        }
        Control BuildSettings()
        {
            var layout=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Margin=Padding.Empty };
            for(int i=0;i<4;i++) layout.RowStyles.Add(new RowStyle(SizeType.Absolute,49));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var appearance=Bar(); var theme=NewCombo(Tr("المظهر"),151); theme.Items.AddRange(new object[]{Tr("داكن"),Tr("فاتح")}); theme.SelectedIndex=Preferences.Dark?0:1;
            appearance.Controls.Add(ActionLabel(Tr("المظهر"),110)); appearance.Controls.Add(theme); layout.Controls.Add(appearance,0,0);
            var locales=Bar(); var language=NewCombo(Tr("اللغة"),151); language.Items.AddRange(new object[]{Tr("العربية"),Tr("الإنجليزية")}); language.SelectedIndex=Preferences.Arabic?0:1;
            locales.Controls.Add(ActionLabel(Tr("اللغة"),110)); locales.Controls.Add(language); layout.Controls.Add(locales,0,1);
            var save=Bar(); save.Controls.Add(ButtonOf(Tr("تطبيق المظهر واللغة"),()=>
            {
                try { Preferences.Save(theme.SelectedIndex==0,language.SelectedIndex==0); ReopenRequested=true; Close(); }
                catch(Exception ex) { Audit(Explain(ex)); status.Text=Tr("تعذّر حفظ الإعدادات."); }
                return Task.CompletedTask;
            },160,true)); layout.Controls.Add(save,0,2);
            layout.Controls.Add(LabelOf(Tr("هتتفتح الواجهة من جديد من غير ما توقف حدود الشبكة."),normal,Muted),0,3);
            return layout;
        }
        Control BuildAudit()
        {
            var p=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=2, Margin=Padding.Empty };
            p.RowStyles.Add(new RowStyle(SizeType.Absolute,47)); p.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var buttons=Bar(); buttons.Controls.Add(ButtonOf(Tr("نسخ السجل"),()=> { try { if(audit.Count>0) Clipboard.SetText(log.Text); } catch { status.Text=Tr("تعذّر نسخ السجل."); } return Task.CompletedTask; },115));
            p.Controls.Add(buttons,0,0);
            log=new TextBox { Multiline=true, ReadOnly=true, Dock=DockStyle.Fill, ScrollBars=ScrollBars.Vertical, BorderStyle=BorderStyle.FixedSingle, RightToLeft=Direction,
                AccessibleDescription=Tr("سجل العمليات والأخطاء في الجلسة الحالية"), BackColor=Surface,ForeColor=Ink, Text=audit.Count==0?Tr("لسه مفيش عمليات في الجلسة دي."):string.Join(Environment.NewLine,audit) };
            p.Controls.Add(log,0,1);return p;
        }
        async Task Run(Func<string> work,Action onSuccess=null,bool record=true,bool useUi=false)
        {
            if(busy||preview) return;
            if(section==2 && appType!=null && !appType.IsDisposed) { packaged=appType.SelectedIndex==1; machineScope=packaged&&allUsers.Checked; }
            busy=true; view.Enabled=false; UseWaitCursor=true; status.ForeColor=Muted; status.Text=Tr("جاري التنفيذ…");
            try
            {
                string message=useUi?work():await Task.Run(work);
                status.Text=message;
                if(record) Audit(message);
                onSuccess?.Invoke();
            }
            catch(Exception ex)
            {
                status.ForeColor=Danger; status.Text=Tr("العملية ما كملتش. التفاصيل في سجل الجلسة.");
                Audit(Explain(ex));
                if(record) MessageBox.Show(this,Explain(ex),Tr("العملية ما كملتش"),MessageBoxButtons.OK,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button1,Preferences.Arabic?MessageBoxOptions.RtlReading|MessageBoxOptions.RightAlign:0);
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
                        visible=bmp.GetPixel(Preferences.Arabic?bmp.Width-20:20,155).GetBrightness()<0.6;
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
                TextRenderer.DrawText(g,Text,Font,new Rectangle(Preferences.Arabic?8:39,0,Width-46,Height),ForeColor,(Preferences.Arabic?TextFormatFlags.Right|TextFormatFlags.RightToLeft:TextFormatFlags.Left)|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
                var state=g.Save(); g.TranslateTransform(Preferences.Arabic?Width-33:12,(Height-17)/2f);
                using(var p=new Pen(Color.FromArgb(226,239,231),1.5f) { StartCap=LineCap.Round, EndCap=LineCap.Round, LineJoin=LineJoin.Round })
                {
                    if(glyph==0) { g.DrawRectangle(p,1,2,16,12); g.DrawLines(p,new[]{new Point(3,9),new Point(6,9),new Point(8,5),new Point(10,11),new Point(12,7),new Point(15,7)}); }
                    else if(glyph==1) { g.DrawLines(p,new[]{new Point(9,1),new Point(16,4),new Point(15,10),new Point(12,14),new Point(9,17),new Point(5,14),new Point(2,10),new Point(2,4),new Point(9,1)});g.DrawLine(p,6,9,12,9); }
                    else if(glyph==2) { for(int x=1;x<=10;x+=9) for(int y=1;y<=10;y+=9)g.DrawRectangle(p,x,y,6,6); }
                    else if(glyph==3) { g.DrawLine(p,5,2,5,14);g.DrawLines(p,new[]{new Point(1,10),new Point(5,14),new Point(9,10)});g.DrawLine(p,13,14,13,2);g.DrawLines(p,new[]{new Point(9,6),new Point(13,2),new Point(17,6)}); }
                    else if(glyph==5) { g.DrawEllipse(p,1,1,15,15); g.DrawEllipse(p,6,6,5,5); }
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
                TextRenderer.DrawText(g,Tr("آخر 60 ثانية"),Font,new Rectangle(10,Height-22,Width-20,19),Muted,TextFormatFlags.Right|TextFormatFlags.VerticalCenter|TextFormatFlags.RightToLeft);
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
