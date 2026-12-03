using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Windows.Forms;

namespace NetCmdQuery
{
    /// <summary>单条命令数据</summary>
    public sealed class CommandEntry
    {
        public string Vendor { get; set; }
        public string DeviceType { get; set; }
        public string Tag { get; set; }
        public string Command { get; set; }
        public string Purpose { get; set; }
        public string Notes { get; set; }
        public string Options { get; set; }
        public string Example { get; set; }

        /// <summary>
        /// 收藏用的唯一键，避免不同厂商同名命令冲突。
        /// 设备类型做规范化：忽略书写顺序与重复项，保证"交换机,路由器"与"路由器,交换机"等价。
        /// </summary>
        public string Key
        {
            get
            {
                return (Vendor ?? "") + "|" + NormalizeDevice(DeviceType) + "|" + (Tag ?? "") + "|" + (Command ?? "");
            }
        }

        /// <summary>
        /// 宽松判重键：仅取厂商 + 命令文本（忽略设备类型、标签、多余空白差异）。
        /// 版本升级时用于识别"用户自己加的命令"，避免因字段规范化而被误判为自定义条目。
        /// </summary>
        public string LooseKey
        {
            get
            {
                return (Vendor ?? "") + "|" + SquashSpace(Command);
            }
        }

        /// <summary>把连续空白压成单个空格并转小写，用于宽松比较</summary>
        private static string SquashSpace(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            StringBuilder sb = new StringBuilder(value.Length);
            bool pendingSpace = false;
            foreach (char ch in value)
            {
                if (ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n')
                {
                    pendingSpace = sb.Length > 0;
                    continue;
                }
                if (pendingSpace) { sb.Append(' '); pendingSpace = false; }
                sb.Append(char.ToLowerInvariant(ch));
            }
            return sb.ToString();
        }

        /// <summary>规范设备类型：按逗号拆分、去空格、去重、排序后重新拼接</summary>
        private static string NormalizeDevice(string device)
        {
            if (string.IsNullOrEmpty(device)) return "";
            string[] parts = device.Split(',')
                .Select(p => p.Trim())
                .Where(p => p.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToArray();
            return string.Join(",", parts);
        }
    }

    /// <summary>cmdlib.json 的根节点</summary>
    public sealed class CommandLibrary
    {
        public int Version { get; set; }
        public List<CommandEntry> Commands { get; set; }

        public CommandLibrary()
        {
            Commands = new List<CommandEntry>();
        }
    }

    public sealed class Form1 : Form
    {
        /// <summary>命令库结构版本：升级时自动用内置模板覆盖旧 json（旧文件备份为 .bak）</summary>
        private const int LibraryVersion = 9;

        private readonly string _jsonPath;
        private readonly string _favPath;
        private List<CommandEntry> _all = new List<CommandEntry>();
        private readonly HashSet<string> _favorites = new HashSet<string>(StringComparer.Ordinal);
        private CommandEntry _current;

        private TextBox _txtSearch;
        private ComboBox _cboVendor;
        private ComboBox _cboDevice;
        private ComboBox _cboTag;
        private CheckBox _chkFavOnly;
        private Button _btnClear;
        private Label _lblCount;
        private ListView _lv;
        private TextBox _txtCommand;
        private TextBox _txtPurpose;
        private TextBox _txtNotes;
        private TextBox _txtOptions;
        private TextBox _txtExample;
        private Button _btnCopy;
        private Button _btnFav;
        private Button _btnTranslate;
        private SplitContainer _split;
        private bool _translated;
        private string _origPurpose = "";
        private string _origNotes = "";
        private string _origOptions = "";

        private static readonly string[] VendorItems = { "全部", "华为", "H3C", "锐捷", "思科" };
        private static readonly string[] DeviceItems = { "全部", "交换机", "路由器" };
        private static readonly string[] TagItems =
        {
            "全部",
            "登录配置", "基础查看", "配置保存重启",
            "接口配置", "VLAN配置", "二层交换", "生成树STP", "链路聚合", "端口安全", "镜像", "IRF堆叠",
            "静态路由", "OSPF", "IS-IS路由", "BGP路由", "路由策略", "IP路由",
            "DHCP服务", "IPv6配置", "IP业务", "VRRP网关冗余", "IP组播", "MPLS", "VPN", "VXLAN",
            "智能无损", "可靠性",
            "ACL", "ACL与QoS", "QoS服务质量", "AAA认证", "网络安全",
            "SNMP", "NTP时间同步", "日志", "网络管理", "系统监控", "故障排查", "设备硬件", "OAA"
        };

        public Form1()
        {
            // 用操作系统层面的真实 exe 路径作为数据目录。
            // 不能用 AppDomain.BaseDirectory 或 Application.ExecutablePath：
            // ILRepack 合并单文件后，二者都会被固化为合并时的输出目录，
            // exe 复制到别处后仍去旧目录找 cmdlib.json。
            // Process.MainModule.FileName 来自进程实际加载的模块路径，始终准确。
            string dir;
            try
            {
                dir = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName);
                if (string.IsNullOrEmpty(dir)) dir = AppDomain.CurrentDomain.BaseDirectory;
            }
            catch
            {
                dir = AppDomain.CurrentDomain.BaseDirectory;
            }
            _jsonPath = Path.Combine(dir, "cmdlib.json");
            _favPath = Path.Combine(dir, "favorite.txt");

            BuildUi();
            LoadCommands();
            LoadFavorites();
            ApplyFilter();
        }

        private void BuildUi()
        {
            Text = "网络设备命令离线查询工具";
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(1200, 800);
            MinimumSize = new Size(960, 640);
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Color.FromArgb(244, 246, 249);

            // ---------------- 顶部：搜索 + 筛选 ----------------
            // 使用 TableLayoutPanel 按单元格分配空间：标签与下拉框各占独立列，
            // 高 DPI 下标签自动变宽也不会挤到下拉框上，彻底避免硬编码坐标带来的重叠。
            TableLayoutPanel top = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = Color.White,
                Padding = new Padding(12, 8, 12, 8)
            };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            top.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // 第一行：搜索框 + 清空按钮
            TableLayoutPanel searchRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 3,
                RowCount = 1,
                Margin = new Padding(0, 0, 0, 4)
            };
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            Label lblSearch = new Label
            {
                Text = "搜索：", AutoSize = true, Anchor = AnchorStyles.Left,
                TextAlign = ContentAlignment.MiddleLeft
            };
            _txtSearch = new TextBox { Dock = DockStyle.Fill };
            _txtSearch.TextChanged += delegate { ApplyFilter(); };

            _btnClear = new Button
            {
                Text = "清空筛选", AutoSize = true, Anchor = AnchorStyles.Left,
                Padding = new Padding(6, 3, 6, 3)
            };
            _btnClear.Click += delegate
            {
                _txtSearch.Text = "";
                _cboVendor.SelectedIndex = 0;
                _cboDevice.SelectedIndex = 0;
                _cboTag.SelectedIndex = 0;
                _chkFavOnly.Checked = false;
            };

            searchRow.Controls.Add(lblSearch, 0, 0);
            searchRow.Controls.Add(_txtSearch, 1, 0);
            searchRow.Controls.Add(_btnClear, 2, 0);

            // 第二行：厂商 / 设备 / 功能 筛选
            TableLayoutPanel filterRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 8,
                RowCount = 1
            };
            filterRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));        // 厂商 label
            filterRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150F));  // 厂商 combo
            filterRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));        // 设备 label
            filterRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130F));  // 设备 combo
            filterRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));        // 功能 label
            filterRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200F));  // 功能 combo
            filterRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));        // 仅看收藏
            filterRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));   // 计数

            Label lblVendor = MakeFilterLabel("厂商：");
            _cboVendor = MakeFilterCombo(VendorItems);
            Label lblDevice = MakeFilterLabel("设备：");
            _cboDevice = MakeFilterCombo(DeviceItems);
            Label lblTag = MakeFilterLabel("功能：");
            _cboTag = MakeFilterCombo(TagItems);

            _cboVendor.SelectedIndex = 0;
            _cboDevice.SelectedIndex = 0;
            _cboTag.SelectedIndex = 0;

            _chkFavOnly = new CheckBox
            {
                Text = "仅看收藏", AutoSize = true, Anchor = AnchorStyles.Left
            };

            _lblCount = new Label
            {
                Text = "共 0 条", Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = Color.FromArgb(90, 90, 90)
            };

            _cboVendor.SelectedIndexChanged += delegate { ApplyFilter(); };
            _cboDevice.SelectedIndexChanged += delegate { ApplyFilter(); };
            _cboTag.SelectedIndexChanged += delegate { ApplyFilter(); };
            _chkFavOnly.CheckedChanged += delegate { ApplyFilter(); };

            filterRow.Controls.Add(lblVendor, 0, 0);
            filterRow.Controls.Add(_cboVendor, 1, 0);
            filterRow.Controls.Add(lblDevice, 2, 0);
            filterRow.Controls.Add(_cboDevice, 3, 0);
            filterRow.Controls.Add(lblTag, 4, 0);
            filterRow.Controls.Add(_cboTag, 5, 0);
            filterRow.Controls.Add(_chkFavOnly, 6, 0);
            filterRow.Controls.Add(_lblCount, 7, 0);

            top.Controls.Add(searchRow, 0, 0);
            top.Controls.Add(filterRow, 0, 1);

            // ---------------- 中部：列表 + 右侧详情 ----------------
            SplitContainer split = new SplitContainer();
            _split = split;
            split.Dock = DockStyle.Fill;
            split.Orientation = Orientation.Vertical;
            split.BackColor = Color.FromArgb(210, 216, 224);
            // SplitContainer 的最小面板尺寸必须等控件有了实际宽度后再设置，
            // 否则在构造函数中会因宽度不足抛出 InvalidOperationException。
            Load += Form1Load;
            // 窗口尺寸变化时分栏位置与列宽都要重算，否则窄窗口下详情面板会被挤没
            Resize += delegate { if (_split != null) ApplySplitLayout(); };
            // 用户拖动分隔条后左面板宽度变化，列宽必须跟着重算
            split.SplitterMoved += delegate { if (_lv != null && _lv.Columns.Count > 0) AdjustColumnWidths(); };

            _lv = new ListView();
            _lv.Dock = DockStyle.Fill;
            _lv.View = View.Details;
            _lv.FullRowSelect = true;
            _lv.MultiSelect = false;
            _lv.HideSelection = false;
            _lv.GridLines = false;
            _lv.Font = new Font("Microsoft YaHei UI", 9F);
            _lv.OwnerDraw = true;
            _lv.Columns.Add("命令", 310);
            _lv.Columns.Add("用途", 230);
            _lv.Columns.Add("厂商", 68);
            _lv.Columns.Add("设备", 68);
            _lv.Columns.Add("功能", 96);
            _lv.DrawColumnHeader += LvDrawColumnHeader;
            _lv.DrawItem += LvDrawItem;
            _lv.DrawSubItem += LvDrawSubItem;
            _lv.SelectedIndexChanged += LvSelectedIndexChanged;
            split.Panel1.Controls.Add(_lv);

            GroupBox gb = new GroupBox
            {
                Text = "命令详情", Dock = DockStyle.Fill,
                Padding = new Padding(10), BackColor = Color.White
            };
            TableLayoutPanel tbl = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 11, Padding = new Padding(6)
            };
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));         // 0 命令 label
            tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 42F));    // 1 命令 box
            tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));         // 2 用途 label
            tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 22F));     // 3 用途 box
            tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));         // 4 注意 label
            tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 22F));     // 5 注意 box
            tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));         // 6 选项 label
            tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 16F));     // 7 选项 box
            tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));         // 8 示例 label
            tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 26F));     // 9 示例 box
            tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));    // 10 按钮

            _txtCommand = MakeBox("Microsoft YaHei UI", false, 26);
            _txtPurpose = MakeBox("Microsoft YaHei UI", true, 56);
            _txtNotes = MakeBox("Microsoft YaHei UI", true, 56);
            _txtOptions = MakeBox("Microsoft YaHei UI", true, 32);
            _txtExample = MakeBox("Microsoft YaHei UI", false, 40);

            AddDetailRow(tbl, 0, "【命令】", _txtCommand);
            AddDetailRow(tbl, 2, "【用途说明】", _txtPurpose);
            AddDetailRow(tbl, 4, "【注意事项】", _txtNotes);
            AddDetailRow(tbl, 6, "【常用选项】", _txtOptions);
            AddDetailRow(tbl, 8, "【配置示例】", _txtExample);

            FlowLayoutPanel actions = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(0, 4, 0, 0)
            };
            _btnCopy = new Button
            {
                Text = "复制命令", Size = new Size(110, 32),
                BackColor = Color.FromArgb(45, 105, 190), ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _btnCopy.FlatAppearance.BorderSize = 0;
            _btnCopy.Click += BtnCopyClick;

            _btnFav = new Button
            {
                Text = "☆ 收藏", Size = new Size(110, 32), FlatStyle = FlatStyle.Flat
            };
            _btnFav.Click += BtnFavClick;

            _btnTranslate = new Button
            {
                Text = "翻译说明", Size = new Size(110, 32), FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(236, 243, 252), ForeColor = Color.FromArgb(32, 78, 138)
            };
            _btnTranslate.FlatAppearance.BorderColor = Color.FromArgb(160, 190, 225);
            _btnTranslate.Click += BtnTranslateClick;

            actions.Controls.Add(_btnCopy);
            actions.Controls.Add(_btnFav);
            actions.Controls.Add(_btnTranslate);
            tbl.Controls.Add(actions, 0, 10);

            gb.Controls.Add(tbl);
            split.Panel2.Controls.Add(gb);

            Controls.Add(split);
            Controls.Add(top);
        }

        private static Label MakeFilterLabel(string text)
        {
            return new Label
            {
                Text = text, AutoSize = true, Anchor = AnchorStyles.Left,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(3, 0, 3, 0)
            };
        }

        /// <summary>
        /// 高 DPI 下系统 DropDownList 会把文字首字裁掉（"全部"显示成"部"），
        /// 改为 OwnerDrawFixed 自绘，并用 TextRenderer 绘制，彻底避免裁剪。
        /// </summary>
        private static ComboBox MakeFilterCombo(string[] items)
        {
            ComboBox c = new ComboBox
            {
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("Microsoft YaHei UI", 9F),
                DrawMode = DrawMode.OwnerDrawFixed,
                Margin = new Padding(3, 2, 3, 2)
            };
            // ItemHeight 按当前 DPI 下的实际字体高度设置，给文字留足垂直空间
            c.ItemHeight = c.Font.Height + 6;
            c.Items.AddRange(items.Cast<object>().ToArray());
            c.DrawItem += delegate(object sender, DrawItemEventArgs ev)
            {
                ComboBox cb = (ComboBox)sender;
                if (ev.Index < 0) return;
                ev.DrawBackground();
                bool selected = (ev.State & DrawItemState.Selected) != 0;
                Color fg = selected ? Color.White : Color.FromArgb(35, 35, 35);
                Rectangle r = ev.Bounds;
                r.Inflate(-3, 0);
                TextRenderer.DrawText(ev.Graphics, cb.Items[ev.Index].ToString(), cb.Font,
                    r, fg, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            };
            return c;
        }

        private void AdjustColumnWidths()
        {
            int clientWidth = _lv.ClientSize.Width - 4;
            if (clientWidth < 100) return;
            // 命令列占一半以上，保证长命令能显示；其余列按百分比分配
            int[] ratios = { 47, 23, 9, 12, 9 };
            int total = 100;
            for (int i = 0; i < ratios.Length && i < _lv.Columns.Count; i++)
                _lv.Columns[i].Width = Math.Max(55, clientWidth * ratios[i] / total);
        }

        private void Form1Load(object sender, EventArgs e)
        {
            ApplySplitLayout();
        }

        /// <summary>记录上次应用的容器宽度，避免 Resize 时重复计算</summary>
        private int _lastSplitWidth = -1;

        /// <summary>
        /// 按当前宽度分配左右面板。窗口很窄时按比例收缩最小宽度，
        /// 保证右侧详情面板始终可见（此前宽度不足时会直接跳过初始化，导致详情面板被挤没）。
        /// </summary>
        private void ApplySplitLayout()
        {
            int width = _split.Width;
            if (width < 200) return;
            if (width == _lastSplitWidth) return;
            _lastSplitWidth = width;

            int half = width / 2 - 10;
            int leftMin = Math.Min(380, Math.Max(120, half));
            int rightMin = Math.Min(360, Math.Max(120, half));
            if (leftMin + rightMin + 20 > width)
            {
                leftMin = Math.Max(80, (width - 40) / 2);
                rightMin = Math.Max(80, width - leftMin - 20);
            }

            try
            {
                // 先把分隔条放到中间，再加最小宽度约束，最后精确设置目标位置，
                // 避免最小宽度与当前分隔位置冲突而抛异常。
                _split.SplitterDistance = Math.Max(1, width / 2);
                _split.Panel1MinSize = leftMin;
                _split.Panel2MinSize = rightMin;

                int desired = (int)(width * 0.56);
                int max = width - rightMin - 12;
                if (desired > max) desired = max;
                if (desired < leftMin) desired = leftMin;
                _split.SplitterDistance = desired;
            }
            catch (InvalidOperationException) { }
            catch (ArgumentException) { }

            AdjustColumnWidths();
        }

        private static TextBox MakeBox(string fontName, bool wrap, int minHeight)
        {
            return new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                WordWrap = wrap,
                ScrollBars = ScrollBars.Vertical,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White,
                Font = new Font(fontName, 9F),
                // 保证多行文字不被压成一行；该值为逻辑像素，高 DPI 下会随窗体自动缩放
                MinimumSize = new Size(0, minHeight),
                Margin = new Padding(2, 0, 2, 5)
            };
        }

        private static void AddDetailRow(TableLayoutPanel tbl, int labelRow, string text, TextBox box)
        {
            Label lbl = new Label
            {
                Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                AutoSize = true,
                ForeColor = Color.FromArgb(60, 70, 85),
                Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold),
                Margin = new Padding(2, 0, 2, 2)
            };
            tbl.Controls.Add(lbl, 0, labelRow);
            tbl.Controls.Add(box, 0, labelRow + 1);
        }

        private void LvDrawColumnHeader(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            e.DrawBackground();
            Rectangle rect = e.Bounds;
            rect.Inflate(-6, 0);
            TextRenderer.DrawText(e.Graphics, e.Header.Text, e.Font, rect,
                Color.FromArgb(45, 55, 70),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }

        private void LvDrawItem(object sender, DrawListViewItemEventArgs e)
        {
            // 背景和文字统一由 DrawSubItem 按“单元格”绘制。
            // 早期版本在这里用 e.Bounds（整行）填充背景并重绘第一列命令，
            // 鼠标悬浮时 ListView 只做局部重绘，整行背景会擦掉其它列已画好的
            // 用途/厂商/设备/功能文字，表现为“描述内容突然消失”。
            e.DrawFocusRectangle();
        }

        private void LvDrawSubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            // 每个单元格独立绘制，互不覆盖；第 0 列也必须在这里绘制，
            // 否则 DrawItem 被单独触发时第一列文字会丢失。
            DrawRowBackground(e.Graphics, e.Bounds, e.Item.Selected);
            DrawCellText(e.Graphics, e.SubItem.Text, e.Bounds,
                e.Item.Selected, e.Item.Font, TextFormatFlags.Left);
        }

        private static void DrawRowBackground(Graphics g, Rectangle bounds, bool selected)
        {
            if (selected)
            {
                using (Brush brush = new SolidBrush(Color.FromArgb(204, 232, 255)))
                    g.FillRectangle(brush, bounds);
            }
            else
            {
                g.FillRectangle(Brushes.White, bounds);
            }
        }

        private static void DrawCellText(Graphics g, string text, Rectangle bounds,
            bool selected, Font font, TextFormatFlags align)
        {
            Rectangle rect = bounds;
            rect.Inflate(-5, -1);
            TextFormatFlags flags = align | TextFormatFlags.VerticalCenter |
                                    TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            Color color = selected ? Color.FromArgb(15, 45, 85) : Color.FromArgb(35, 35, 35);
            TextRenderer.DrawText(g, text, font, rect, color, flags);
        }

        private void LvSelectedIndexChanged(object sender, EventArgs e)
        {
            CommandEntry entry = _lv.SelectedItems.Count > 0
                ? _lv.SelectedItems[0].Tag as CommandEntry
                : null;
            ShowDetail(entry);
        }

        private void ShowDetail(CommandEntry entry)
        {
            _current = entry;
            if (entry == null)
            {
                _txtCommand.Text = "";
                _txtPurpose.Text = "";
                _txtNotes.Text = "";
                _txtOptions.Text = "";
                _txtExample.Text = "";
                _btnFav.Text = "☆ 收藏";
                _btnCopy.Enabled = false;
                _btnFav.Enabled = false;
                _btnTranslate.Enabled = false;
                _btnTranslate.Text = "翻译说明";
                _translated = false;
                return;
            }

            _btnCopy.Enabled = true;
            _btnFav.Enabled = true;
            _origPurpose = entry.Purpose ?? "";
            _origNotes = entry.Notes ?? "";
            _origOptions = entry.Options ?? "";
            _translated = false;
            _btnTranslate.Text = "翻译说明";
            _btnTranslate.Enabled = HasEnglish(_origPurpose) || HasEnglish(_origNotes) || HasEnglish(_origOptions);
            _txtCommand.Text = entry.Command ?? "";
            _txtPurpose.Text = _origPurpose;
            _txtNotes.Text = _origNotes;
            _txtOptions.Text = _origOptions;
            _txtExample.Text = entry.Example ?? "";
            _btnFav.Text = _favorites.Contains(entry.Key) ? "★ 取消收藏" : "☆ 收藏";
        }

        private static bool HasEnglish(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i + 1 < s.Length; i++)
                if ((s[i] >= 'A' && s[i] <= 'Z') || (s[i] >= 'a' && s[i] <= 'z'))
                    if ((s[i + 1] >= 'A' && s[i + 1] <= 'Z') || (s[i + 1] >= 'a' && s[i + 1] <= 'z'))
                        return true;
            return false;
        }

        private void BtnTranslateClick(object sender, EventArgs e)
        {
            if (_current == null) return;
            if (_translated)
            {
                _txtPurpose.Text = _origPurpose;
                _txtNotes.Text = _origNotes;
                _txtOptions.Text = _origOptions;
                _translated = false;
                _btnTranslate.Text = "翻译说明";
                return;
            }

            try
            {
                _txtPurpose.Text = OfflineTranslator.Translate("purpose", _origPurpose);
                _txtNotes.Text = OfflineTranslator.Translate("notes", _origNotes);
                _txtOptions.Text = OfflineTranslator.Translate("options", _origOptions);
                _translated = true;
                _btnTranslate.Text = "还原原文";
            }
            catch
            {
                _btnTranslate.Text = "翻译失败";
            }
        }

        private void BtnCopyClick(object sender, EventArgs e)
        {
            if (_current == null || string.IsNullOrEmpty(_current.Command)) return;
            try
            {
                Clipboard.SetText(_current.Command);
                _btnCopy.Text = "已复制";
                Timer timer = new Timer();
                timer.Interval = 1200;
                timer.Tick += delegate
                {
                    timer.Stop();
                    timer.Dispose();
                    _btnCopy.Text = "复制命令";
                };
                timer.Start();
            }
            catch (Exception ex)
            {
                MessageBox.Show("复制失败：" + ex.Message, "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void BtnFavClick(object sender, EventArgs e)
        {
            if (_current == null) return;
            string key = _current.Key;
            if (_favorites.Contains(key)) _favorites.Remove(key);
            else _favorites.Add(key);
            SaveFavorites();
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            string q = (_txtSearch.Text ?? "").Trim();
            string vendor = _cboVendor.SelectedItem as string ?? "全部";
            string device = _cboDevice.SelectedItem as string ?? "全部";
            string tag = _cboTag.SelectedItem as string ?? "全部";
            bool favOnly = _chkFavOnly.Checked;
            CommandEntry keep = _current;

            IEnumerable<CommandEntry> src = _all;
            if (vendor != "全部") src = src.Where(x => x.Vendor == vendor);
            if (device != "全部") src = src.Where(x => DeviceMatches(x.DeviceType, device));
            if (tag != "全部") src = src.Where(x => x.Tag == tag);
            if (favOnly) src = src.Where(x => _favorites.Contains(x.Key));

            if (q.Length > 0)
            {
                src = src.Where(x =>
                    Has(x.Command, q) || Has(x.Purpose, q) || Has(x.Notes, q) ||
                    Has(x.Options, q) || Has(x.Example, q) || Has(x.Tag, q) ||
                    Has(x.Vendor, q) || Has(x.DeviceType, q));
            }

            List<CommandEntry> list = src.ToList();
            _lv.BeginUpdate();
            _lv.Items.Clear();
            foreach (CommandEntry x in list)
            {
                ListViewItem item = new ListViewItem(_favorites.Contains(x.Key) ? "★ " + x.Command : x.Command);
                item.SubItems.Add(x.Purpose ?? "");
                item.SubItems.Add(x.Vendor ?? "");
                item.SubItems.Add(DisplayDevice(x.DeviceType));
                item.SubItems.Add(x.Tag ?? "");
                item.Tag = x;
                _lv.Items.Add(item);
            }
            _lv.EndUpdate();
            _lblCount.Text = "共 " + list.Count + " 条";

            if (keep != null)
            {
                foreach (ListViewItem it in _lv.Items)
                {
                    if (ReferenceEquals(it.Tag, keep))
                    {
                        it.Selected = true;
                        return;
                    }
                }
            }
            ShowDetail(null);
        }

        /// <summary>
        /// 设备类型匹配：字段可为"交换机,路由器"这类多值（逗号分隔），
        /// 只要包含所选设备即命中；单值写法完全向后兼容。
        /// </summary>
        private static bool DeviceMatches(string entryDevice, string selected)
        {
            if (selected == "全部") return true;
            if (string.IsNullOrEmpty(entryDevice)) return false;
            foreach (string part in entryDevice.Split(','))
            {
                if (part.Trim() == selected) return true;
            }
            return false;
        }

        /// <summary>
        /// 列表显示用：单值原样显示；多值缩写为"交换/路由"，避免窄列被裁切。
        /// </summary>
        private static string DisplayDevice(string entryDevice)
        {
            if (string.IsNullOrEmpty(entryDevice)) return "";
            string[] parts = entryDevice.Split(',')
                .Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
            if (parts.Length <= 1) return entryDevice;
            return string.Join("/", parts.Select(p =>
                p == "交换机" ? "交换" : (p == "路由器" ? "路由" : p)));
        }

        private static bool Has(string value, string q)
        {
            return !string.IsNullOrEmpty(value) &&
                   value.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void LoadCommands()
        {
            try
            {
                JsonSerializerOptions writeOpt = new JsonSerializerOptions();
                writeOpt.WriteIndented = true;
                writeOpt.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
                JsonSerializerOptions readOpt = new JsonSerializerOptions();
                readOpt.PropertyNameCaseInsensitive = true;

                bool needWrite = false;
                CommandLibrary data = null;

                if (!File.Exists(_jsonPath))
                {
                    // 首次运行：生成完整内置库
                    data = new CommandLibrary();
                    needWrite = true;
                }
                else
                {
                    string json = File.ReadAllText(_jsonPath, Encoding.UTF8);
                    data = JsonSerializer.Deserialize<CommandLibrary>(json, readOpt);
                    if (data == null) data = new CommandLibrary();

                    // 版本低于内置版本：备份旧文件后用完整内置库覆盖升级
                    if (data.Version < LibraryVersion)
                    {
                        try
                        {
                            string bak = _jsonPath + ".bak";
                            if (File.Exists(bak)) File.Delete(bak);
                            File.Copy(_jsonPath, bak, true);
                        }
                        catch { }
                        needWrite = true;
                    }
                }

                if (needWrite)
                {
                    // 命令库较大，首次生成需数秒，给出等待光标避免被误认为卡死
                    Cursor previous = Cursor.Current;
                    Cursor.Current = Cursors.WaitCursor;
                    try
                    {
                        List<CommandEntry> built = BuildTemplate();
                        // 用户自定义了命令但版本较低时，保留其自定义条目并追加到内置库后面
                        List<CommandEntry> custom = new List<CommandEntry>();
                        if (data.Commands != null)
                        {
                            HashSet<string> builtKeys = new HashSet<string>(StringComparer.Ordinal);
                            HashSet<string> builtLoose = new HashSet<string>(StringComparer.Ordinal);
                            foreach (CommandEntry b in built)
                            {
                                builtKeys.Add(b.Key);
                                builtLoose.Add(b.LooseKey);
                            }
                            foreach (CommandEntry c in data.Commands)
                            {
                                if (c == null || string.IsNullOrEmpty(c.Command)) continue;
                                if (builtKeys.Contains(c.Key)) continue;
                                // 字段被规范化过（空白差异）的内置命令也视为已存在，不重复保留
                                if (builtLoose.Contains(c.LooseKey)) continue;
                                custom.Add(c);
                            }
                        }
                        data.Version = LibraryVersion;
                        data.Commands = built;
                        data.Commands.AddRange(custom);
                        File.WriteAllText(_jsonPath, JsonSerializer.Serialize(data, writeOpt), new UTF8Encoding(false));
                    }
                    finally
                    {
                        Cursor.Current = previous;
                    }
                }

                _all = data.Commands == null ? new List<CommandEntry>() : data.Commands;
            }
            catch (Exception ex)
            {
                _all = BuildTemplate();
                MessageBox.Show("命令库读取失败，本次使用内置模板（未覆盖文件）：" + ex.Message,
                    "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void LoadFavorites()
        {
            try
            {
                if (!File.Exists(_favPath)) return;

                // 设备类型由单值升级为多值后，旧收藏键里的单设备写法要迁移到新键，
                // 否则用户此前收藏的 ACL 等命令会表现为"收藏丢失"。
                Dictionary<string, string> migrate = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (CommandEntry e in _all)
                {
                    string[] devices = (e.DeviceType ?? "").Split(',')
                        .Select(d => d.Trim()).Where(d => d.Length > 0)
                        .Distinct(StringComparer.Ordinal).ToArray();
                    if (devices.Length < 2) continue;
                    foreach (string one in devices)
                    {
                        string oldKey = (e.Vendor ?? "") + "|" + one + "|" + (e.Tag ?? "") + "|" + (e.Command ?? "");
                        migrate[oldKey] = e.Key;
                    }
                }

                bool changed = false;
                foreach (string line in File.ReadAllLines(_favPath, Encoding.UTF8))
                {
                    string s = line.Trim();
                    if (s.Length == 0) continue;
                    string target;
                    if (migrate.TryGetValue(s, out target) && target != s)
                    {
                        s = target;
                        changed = true;
                    }
                    _favorites.Add(s);
                }
                if (changed)
                    File.WriteAllLines(_favPath, _favorites.ToArray(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                MessageBox.Show("收藏记录读取失败：" + ex.Message, "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void SaveFavorites()
        {
            try
            {
                File.WriteAllLines(_favPath, _favorites.ToArray(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                MessageBox.Show("收藏记录保存失败：" + ex.Message, "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>嵌入资源名（gzip 压缩、TAB 分隔的模板文本）</summary>
        private const string TemplateResource = "NetCmdQuery.cmdlib.template.dat";

        private static List<CommandEntry> _templateCache;

        /// <summary>内置命令模板：从嵌入资源读取。调用方可能修改返回的列表，故每次返回副本。</summary>
        private static List<CommandEntry> BuildTemplate()
        {
            if (_templateCache == null) _templateCache = LoadTemplateFromResource();
            return new List<CommandEntry>(_templateCache);
        }

        /// <summary>解压并解析嵌入资源（每行一条命令，8 个字段以 TAB 分隔）</summary>
        private static List<CommandEntry> LoadTemplateFromResource()
        {
            List<CommandEntry> list = new List<CommandEntry>();
            string text;
            try
            {
                using (Stream raw = Assembly.GetExecutingAssembly().GetManifestResourceStream(TemplateResource))
                {
                    if (raw == null) return list;
                    using (GZipStream gz = new GZipStream(raw, CompressionMode.Decompress))
                    using (StreamReader sr = new StreamReader(gz, Encoding.UTF8))
                    {
                        text = sr.ReadToEnd();
                    }
                }
            }
            catch
            {
                return list;
            }

            string[] lines = text.Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawLine in lines)
            {
                string line = rawLine.TrimEnd('\r');
                if (line.Length == 0) continue;
                string[] f = line.Split('\t');
                if (f.Length < 8) continue;
                CommandEntry e = new CommandEntry();
                e.Vendor = f[0];
                e.DeviceType = f[1];
                e.Tag = f[2];
                e.Command = f[3];
                e.Purpose = f[4];
                e.Notes = f[5];
                e.Options = f[6];
                e.Example = f[7];
                list.Add(e);
            }
            return list;
        }
    }
}
