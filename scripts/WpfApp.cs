using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using WF = System.Windows.Forms;
using SD = System.Drawing;

namespace AgyWpf
{
    internal static class NativeMethods
    {
        public const int SW_HIDE = 0;
        public const int SW_SHOWNOACTIVATE = 4;

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr hIcon);
    }

    internal sealed class CardViewRefs
    {
        public string Id;
        public Border CardBorder;
        public DockPanel CardHeader;
        public TextBlock TimeText;
        public Border ToolBadge;
        public TextBlock ToolText;
        public Button CopyBtn;
        public Button RetranslateBtn;
        public StackPanel BodyPanel;
        public List<TextBlock> TranslationTexts;
        public TextBlock StatusText;
        public Button ActionBtn;
        public StackPanel RawWrap;
        public Button RawToggleBtn;
        public Border RawContentBox;
        public TextBlock RawContentText;
        public bool RawExpanded;
        public Dictionary<string, object> Data;
    }

    internal sealed class SessionChoice
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public bool FollowLatest { get; set; }
        public override string ToString() { return Label ?? ""; }
    }

    public sealed class AgyOverlayWindow : Window
    {
        private readonly string _baseUrl;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private readonly uint _selfPid;

        // State
        private bool _isDark = false;
        private double _bgOpacity = 1.0;
        private string _windowMode = "follow_agy";
        private bool _collapsed = false;
        private bool _isHovered = false;
        private bool _settingsOpen = false;
        private bool _comboOpen = false;
        private bool _followLatest = true;
        private string _activeSessionId = "";
        private string _provider = "google_gtx";
        private string _proxyMode = "system";
        private string _customProxy = "";
        private string _aiEndpoint = "https://api.openai.com/v1/chat/completions";
        private string _aiApiKey = "";
        private string _aiModel = "gpt-4o-mini";
        private string _aiSystemPrompt = "";
        private string _proxyUrlText = "";
        private bool _hasWindowBounds = false;
        private double _expandedWidth = 400;
        private double _expandedHeight = 680;
        private bool _suppressUiEvents = false;
        private bool _closing = false;
        private bool _autoScroll = true;

        private readonly List<Dictionary<string, object>> _sessions = new List<Dictionary<string, object>>();
        private readonly List<Dictionary<string, object>> _items = new List<Dictionary<string, object>>();
        private readonly Dictionary<string, CardViewRefs> _cardMap = new Dictionary<string, CardViewRefs>();

        // UI Elements
        private Border _rootBorder;
        private Grid _expandedGrid;
        private Border _pillBorder;
        private Ellipse _pillDot;
        private TextBlock _pillTitle;
        private Button _pillExpandBtn;

        private Border _headerBorder;
        private Ellipse _statusDot;
        private ComboBox _sessionCombo;
        private Button _themeBtn;
        private TextBlock _themeIcon;
        private Button _pinBtn;
        private TextBlock _pinIcon;
        private Button _collapseBtn;
        private Button _settingsBtn;
        private Button _closeBtn;

        private ScrollViewer _scrollViewer;
        private StackPanel _cardsPanel;
        private TextBlock _emptyText;
        private Button _scrollLatestBtn;

        private Border _footerBorder;
        private TextBlock _footerModeText;
        private TextBlock _footerEngineText;
        private TextBlock _footerProxyText;

        private Border _settingsOverlay;
        private Border _settingsCard;
        private TextBlock _settingsTitle;
        private Slider _opacitySlider;
        private TextBlock _opacityValueText;
        private ComboBox _providerCombo;
        private ComboBox _proxyModeCombo;
        private StackPanel _customProxyPanel;
        private TextBox _customProxyBox;
        private StackPanel _aiFieldsPanel;
        private TextBox _aiEndpointBox;
        private TextBox _aiApiKeyBox;
        private TextBox _aiModelBox;
        private TextBox _aiPromptBox;
        private Button _testTranslateBtn;
        private Button _saveSettingsBtn;
        private Button _closeSettingsBtn;

        private Border _toastBorder;
        private TextBlock _toastText;

        private DispatcherTimer _fgTimer;
        private DispatcherTimer _opacitySaveTimer;
        private DispatcherTimer _toastTimer;
        private Thread _sseThread;
        private HttpWebRequest _sseReq;
        private bool _isHiddenByFollow = false;
        private bool _manualHidden = false;
        private WF.NotifyIcon _trayIcon;
        private IntPtr _trayIconHandle = IntPtr.Zero;

        public AgyOverlayWindow(string baseUrl)
        {
            _baseUrl = (baseUrl ?? "").TrimEnd('/');
            _selfPid = (uint)Process.GetCurrentProcess().Id;
            _json.MaxJsonLength = 16 * 1024 * 1024;

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            Title = "AGY 思考翻译";
            MinWidth = 160;
            MinHeight = 40;
            Width = 400;
            Height = Math.Min(680, SystemParameters.WorkArea.Height - 40);
            Left = SystemParameters.WorkArea.Right - Width - 18;
            Top = SystemParameters.WorkArea.Top + 60;

            BuildVisualTree();
            LoadInitialState();
            ApplyThemeAndOpacity();
            InitTrayIcon();

            MouseEnter += OnWindowMouseEnter;
            MouseLeave += OnWindowMouseLeave;
            Closing += OnWindowClosing;
            Loaded += OnWindowLoaded;
        }

        private void InitTrayIcon()
        {
            try
            {
                using (SD.Bitmap bmp = new SD.Bitmap(32, 32))
                using (SD.Graphics g = SD.Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
                    g.TextRenderingHint = SD.Text.TextRenderingHint.AntiAliasGridFit;
                    g.Clear(SD.Color.Transparent);
                    using (SD.Drawing2D.GraphicsPath path = new SD.Drawing2D.GraphicsPath())
                    {
                        int d = 14;
                        path.AddArc(1, 1, d, d, 180, 90);
                        path.AddArc(31 - d, 1, d, d, 270, 90);
                        path.AddArc(31 - d, 31 - d, d, d, 0, 90);
                        path.AddArc(1, 31 - d, d, d, 90, 90);
                        path.CloseFigure();
                        using (SD.SolidBrush bgBrush = new SD.SolidBrush(SD.Color.FromArgb(255, 59, 130, 246)))
                        {
                            g.FillPath(bgBrush, path);
                        }
                    }
                    using (SD.Font f = new SD.Font("Microsoft YaHei UI", 14f, SD.FontStyle.Bold, SD.GraphicsUnit.Pixel))
                    using (SD.StringFormat sf = new SD.StringFormat())
                    {
                        sf.Alignment = SD.StringAlignment.Center;
                        sf.LineAlignment = SD.StringAlignment.Center;
                        g.DrawString("译", f, SD.Brushes.White, new SD.RectangleF(0, 1, 32, 31), sf);
                    }
                    _trayIconHandle = bmp.GetHicon();
                }

                _trayIcon = new WF.NotifyIcon();
                _trayIcon.Icon = SD.Icon.FromHandle(_trayIconHandle);
                _trayIcon.Text = "AGY 思考翻译悬浮窗";
                _trayIcon.Visible = true;

                WF.ContextMenuStrip menu = new WF.ContextMenuStrip();
                WF.ToolStripMenuItem toggleItem = new WF.ToolStripMenuItem("显示 / 隐藏悬浮窗");
                toggleItem.Click += delegate { Dispatcher.BeginInvoke((Action)delegate { ToggleVisibilityFromTray(); }); };
                menu.Items.Add(toggleItem);

                WF.ToolStripMenuItem collapseItem = new WF.ToolStripMenuItem("折叠 / 展开胶囊");
                collapseItem.Click += delegate { Dispatcher.BeginInvoke((Action)delegate { ShowFromTray(); SetCollapsed(!_collapsed, true); }); };
                menu.Items.Add(collapseItem);

                WF.ToolStripMenuItem pinItem = new WF.ToolStripMenuItem("切换跟随 AGY / 全局置顶");
                pinItem.Click += delegate { Dispatcher.BeginInvoke((Action)delegate { OnTogglePinClick(null, null); }); };
                menu.Items.Add(pinItem);

                WF.ToolStripMenuItem settingsItem = new WF.ToolStripMenuItem("设置与透明度");
                settingsItem.Click += delegate { Dispatcher.BeginInvoke((Action)delegate { ShowFromTray(); ToggleSettings(true); }); };
                menu.Items.Add(settingsItem);

                menu.Items.Add(new WF.ToolStripSeparator());

                WF.ToolStripMenuItem exitItem = new WF.ToolStripMenuItem("退出");
                exitItem.Click += delegate { Dispatcher.BeginInvoke((Action)delegate { Close(); }); };
                menu.Items.Add(exitItem);

                _trayIcon.ContextMenuStrip = menu;
                _trayIcon.MouseClick += delegate(object s, WF.MouseEventArgs e)
                {
                    if (e.Button == WF.MouseButtons.Left)
                    {
                        Dispatcher.BeginInvoke((Action)delegate { ShowFromTray(); });
                    }
                };
                _trayIcon.DoubleClick += delegate { Dispatcher.BeginInvoke((Action)delegate { ShowFromTray(); }); };
            }
            catch { }
        }

        private void ShowFromTray()
        {
            _manualHidden = false;
            _isHiddenByFollow = false;
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNOACTIVATE);
            }
            Show();
            Activate();
        }

        private void ToggleVisibilityFromTray()
        {
            if (_manualHidden || _isHiddenByFollow || Visibility != Visibility.Visible)
            {
                ShowFromTray();
            }
            else
            {
                _manualHidden = true;
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    NativeMethods.ShowWindow(hwnd, NativeMethods.SW_HIDE);
                }
            }
        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            StartForegroundWatcher();
            StartSseThread();
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            _closing = true;
            try
            {
                if (_fgTimer != null) _fgTimer.Stop();
                if (_opacitySaveTimer != null) _opacitySaveTimer.Stop();
                if (_toastTimer != null) _toastTimer.Stop();
                if (_sseReq != null) _sseReq.Abort();
            }
            catch { }

            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            if (_trayIconHandle != IntPtr.Zero)
            {
                NativeMethods.DestroyIcon(_trayIconHandle);
                _trayIconHandle = IntPtr.Zero;
            }

            PersistWindowBoundsSync();
            try
            {
                HttpPostJson(_baseUrl + "/api/shutdown", new Dictionary<string, object>(), 800);
            }
            catch { }
        }

        private void OnWindowMouseEnter(object sender, MouseEventArgs e)
        {
            if (!_isHovered)
            {
                _isHovered = true;
                ApplyThemeAndOpacity();
            }
        }

        private void OnWindowMouseLeave(object sender, MouseEventArgs e)
        {
            if (_isHovered && !_comboOpen && !_settingsOpen)
            {
                _isHovered = false;
                ApplyThemeAndOpacity();
            }
        }

        private void BuildVisualTree()
        {
            _rootBorder = new Border();
            _rootBorder.CornerRadius = new CornerRadius(12);
            _rootBorder.BorderThickness = new Thickness(1);
            _rootBorder.ClipToBounds = true;

            Grid rootGrid = new Grid();
            _rootBorder.Child = rootGrid;

            // 1. Expanded Layout
            _expandedGrid = new Grid();
            _expandedGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _expandedGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _expandedGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            BuildHeader();
            Grid.SetRow(_headerBorder, 0);
            _expandedGrid.Children.Add(_headerBorder);

            // Body container
            Grid bodyGrid = new Grid();
            Grid.SetRow(bodyGrid, 1);

            _scrollViewer = new ScrollViewer();
            _scrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _scrollViewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _scrollViewer.Padding = new Thickness(10, 8, 10, 8);
            _scrollViewer.Style = CreateSlimScrollViewerStyle();
            _scrollViewer.ScrollChanged += OnScrollChanged;

            _cardsPanel = new StackPanel();
            _cardsPanel.Orientation = Orientation.Vertical;
            _scrollViewer.Content = _cardsPanel;
            bodyGrid.Children.Add(_scrollViewer);

            _emptyText = new TextBlock();
            _emptyText.Text = "正在等待 Antigravity 思考记录…";
            _emptyText.FontSize = 13;
            _emptyText.HorizontalAlignment = HorizontalAlignment.Center;
            _emptyText.VerticalAlignment = VerticalAlignment.Center;
            _emptyText.TextAlignment = TextAlignment.Center;
            _emptyText.Opacity = 0.7;
            bodyGrid.Children.Add(_emptyText);

            _scrollLatestBtn = new Button();
            _scrollLatestBtn.Content = "↓ 最新";
            _scrollLatestBtn.Padding = new Thickness(10, 4, 10, 4);
            _scrollLatestBtn.FontSize = 12;
            _scrollLatestBtn.Cursor = Cursors.Hand;
            _scrollLatestBtn.HorizontalAlignment = HorizontalAlignment.Right;
            _scrollLatestBtn.VerticalAlignment = VerticalAlignment.Bottom;
            _scrollLatestBtn.Margin = new Thickness(0, 0, 14, 10);
            _scrollLatestBtn.Visibility = Visibility.Collapsed;
            _scrollLatestBtn.Style = CreatePillButtonStyle();
            _scrollLatestBtn.Click += delegate
            {
                _autoScroll = true;
                _scrollLatestBtn.Visibility = Visibility.Collapsed;
                _scrollViewer.ScrollToEnd();
            };
            bodyGrid.Children.Add(_scrollLatestBtn);

            _expandedGrid.Children.Add(bodyGrid);

            BuildFooter();
            Grid.SetRow(_footerBorder, 2);
            _expandedGrid.Children.Add(_footerBorder);

            rootGrid.Children.Add(_expandedGrid);

            // 2. Settings Overlay
            BuildSettingsOverlay();
            rootGrid.Children.Add(_settingsOverlay);

            // 3. Collapsed Pill
            BuildPillView();
            rootGrid.Children.Add(_pillBorder);

            // 4. Toast
            _toastBorder = new Border();
            _toastBorder.CornerRadius = new CornerRadius(8);
            _toastBorder.Padding = new Thickness(12, 6, 12, 6);
            _toastBorder.HorizontalAlignment = HorizontalAlignment.Center;
            _toastBorder.VerticalAlignment = VerticalAlignment.Bottom;
            _toastBorder.Margin = new Thickness(0, 0, 0, 38);
            _toastBorder.Visibility = Visibility.Collapsed;
            _toastBorder.IsHitTestVisible = false;
            _toastText = new TextBlock();
            _toastText.FontSize = 12;
            _toastText.Foreground = Brushes.White;
            _toastBorder.Child = _toastText;
            rootGrid.Children.Add(_toastBorder);

            // 5. Resize Thumbs (left, right, bottom, bl, br)
            AddResizeThumbs(rootGrid);

            Content = _rootBorder;
        }

        private void BuildHeader()
        {
            _headerBorder = new Border();
            _headerBorder.Padding = new Thickness(8, 6, 8, 6);
            _headerBorder.BorderThickness = new Thickness(0, 0, 0, 1);
            _headerBorder.MouseLeftButtonDown += OnDragAreaMouseDown;

            DockPanel dock = new DockPanel();
            dock.LastChildFill = true;

            // Left: grip + status dot
            StackPanel leftPanel = new StackPanel();
            leftPanel.Orientation = Orientation.Horizontal;
            leftPanel.VerticalAlignment = VerticalAlignment.Center;
            leftPanel.Cursor = Cursors.SizeAll;
            leftPanel.MouseLeftButtonDown += OnDragAreaMouseDown;

            TextBlock grip = new TextBlock();
            grip.Text = "⋮⋮";
            grip.FontSize = 13;
            grip.FontWeight = FontWeights.Bold;
            grip.Margin = new Thickness(2, 0, 6, 0);
            grip.VerticalAlignment = VerticalAlignment.Center;
            grip.Opacity = 0.55;
            leftPanel.Children.Add(grip);

            _statusDot = new Ellipse();
            _statusDot.Width = 8;
            _statusDot.Height = 8;
            _statusDot.Fill = new SolidColorBrush(Color.FromRgb(16, 185, 129));
            _statusDot.Margin = new Thickness(0, 0, 6, 0);
            _statusDot.VerticalAlignment = VerticalAlignment.Center;
            leftPanel.Children.Add(_statusDot);

            DockPanel.SetDock(leftPanel, Dock.Left);
            dock.Children.Add(leftPanel);

            // Right buttons
            StackPanel rightPanel = new StackPanel();
            rightPanel.Orientation = Orientation.Horizontal;
            rightPanel.VerticalAlignment = VerticalAlignment.Center;

            _themeIcon = new TextBlock();
            _themeIcon.Text = "☀";
            _themeIcon.FontSize = 13;
            _themeBtn = CreateIconButton(_themeIcon, "切换浅色/深色主题");
            _themeBtn.Click += OnToggleThemeClick;
            rightPanel.Children.Add(_themeBtn);

            _pinIcon = new TextBlock();
            _pinIcon.Text = "📌";
            _pinIcon.FontSize = 12;
            _pinBtn = CreateIconButton(_pinIcon, "切换：跟随 AGY / 全局置顶");
            _pinBtn.Click += OnTogglePinClick;
            rightPanel.Children.Add(_pinBtn);

            TextBlock colIcon = new TextBlock();
            colIcon.Text = "—";
            colIcon.FontSize = 12;
            colIcon.FontWeight = FontWeights.Bold;
            _collapseBtn = CreateIconButton(colIcon, "折叠为小胶囊");
            _collapseBtn.Click += OnToggleCollapseClick;
            rightPanel.Children.Add(_collapseBtn);

            TextBlock setIcon = new TextBlock();
            setIcon.Text = "⚙";
            setIcon.FontSize = 13;
            _settingsBtn = CreateIconButton(setIcon, "打开设置与透明度调节");
            _settingsBtn.Click += delegate { ToggleSettings(!_settingsOpen); };
            rightPanel.Children.Add(_settingsBtn);

            TextBlock closeIcon = new TextBlock();
            closeIcon.Text = "✕";
            closeIcon.FontSize = 12;
            _closeBtn = CreateIconButton(closeIcon, "关闭悬浮窗");
            _closeBtn.Click += delegate { Close(); };
            rightPanel.Children.Add(_closeBtn);

            DockPanel.SetDock(rightPanel, Dock.Right);
            dock.Children.Add(rightPanel);

            // Center: Session ComboBox
            _sessionCombo = new ComboBox();
            _sessionCombo.Height = 26;
            _sessionCombo.FontSize = 12;
            _sessionCombo.Margin = new Thickness(2, 0, 6, 0);
            _sessionCombo.VerticalAlignment = VerticalAlignment.Center;
            _sessionCombo.Style = CreateFlatComboBoxStyle();
            _sessionCombo.SelectionChanged += OnSessionComboChanged;
            _sessionCombo.DropDownOpened += delegate { _comboOpen = true; ApplyThemeAndOpacity(); };
            _sessionCombo.DropDownClosed += delegate { _comboOpen = false; ApplyThemeAndOpacity(); };
            dock.Children.Add(_sessionCombo);

            _headerBorder.Child = dock;
        }

        private void BuildFooter()
        {
            _footerBorder = new Border();
            _footerBorder.Padding = new Thickness(10, 5, 10, 6);
            _footerBorder.BorderThickness = new Thickness(0, 1, 0, 0);
            _footerBorder.MouseLeftButtonDown += OnDragAreaMouseDown;

            DockPanel dock = new DockPanel();
            _footerModeText = new TextBlock();
            _footerModeText.FontSize = 11;
            _footerModeText.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(_footerModeText, Dock.Left);
            dock.Children.Add(_footerModeText);

            _footerProxyText = new TextBlock();
            _footerProxyText.FontSize = 11;
            _footerProxyText.HorizontalAlignment = HorizontalAlignment.Right;
            DockPanel.SetDock(_footerProxyText, Dock.Right);
            dock.Children.Add(_footerProxyText);

            _footerEngineText = new TextBlock();
            _footerEngineText.FontSize = 11;
            _footerEngineText.TextTrimming = TextTrimming.CharacterEllipsis;
            dock.Children.Add(_footerEngineText);

            _footerBorder.Child = dock;
        }

        private void BuildPillView()
        {
            _pillBorder = new Border();
            _pillBorder.CornerRadius = new CornerRadius(18);
            _pillBorder.Padding = new Thickness(12, 6, 8, 6);
            _pillBorder.Visibility = Visibility.Collapsed;
            _pillBorder.Cursor = Cursors.SizeAll;
            _pillBorder.MouseLeftButtonDown += OnDragAreaMouseDown;

            DockPanel dock = new DockPanel();
            _pillDot = new Ellipse();
            _pillDot.Width = 8;
            _pillDot.Height = 8;
            _pillDot.Fill = new SolidColorBrush(Color.FromRgb(16, 185, 129));
            _pillDot.Margin = new Thickness(0, 0, 8, 0);
            _pillDot.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(_pillDot, Dock.Left);
            dock.Children.Add(_pillDot);

            TextBlock expIcon = new TextBlock();
            expIcon.Text = "⤢";
            expIcon.FontSize = 13;
            _pillExpandBtn = CreateIconButton(expIcon, "展开悬浮窗");
            _pillExpandBtn.Click += OnToggleCollapseClick;
            DockPanel.SetDock(_pillExpandBtn, Dock.Right);
            dock.Children.Add(_pillExpandBtn);

            _pillTitle = new TextBlock();
            _pillTitle.Text = "AGY 思考";
            _pillTitle.FontSize = 12.5;
            _pillTitle.FontWeight = FontWeights.SemiBold;
            _pillTitle.VerticalAlignment = VerticalAlignment.Center;
            dock.Children.Add(_pillTitle);

            _pillBorder.Child = dock;
        }

        private void BuildSettingsOverlay()
        {
            _settingsOverlay = new Border();
            _settingsOverlay.Visibility = Visibility.Collapsed;
            _settingsOverlay.Padding = new Thickness(12);
            _settingsOverlay.Background = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0));

            _settingsCard = new Border();
            _settingsCard.CornerRadius = new CornerRadius(10);
            _settingsCard.BorderThickness = new Thickness(1);
            _settingsCard.Padding = new Thickness(14);
            _settingsCard.VerticalAlignment = VerticalAlignment.Top;
            _settingsOverlay.Child = _settingsCard;

            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.Style = CreateSlimScrollViewerStyle();
            _settingsCard.Child = sv;

            StackPanel stack = new StackPanel();
            sv.Content = stack;

            // Header
            DockPanel sh = new DockPanel();
            sh.Margin = new Thickness(0, 0, 0, 10);
            _settingsTitle = new TextBlock();
            _settingsTitle.Text = "悬浮窗设置";
            _settingsTitle.FontSize = 14;
            _settingsTitle.FontWeight = FontWeights.SemiBold;
            _settingsTitle.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(_settingsTitle, Dock.Left);
            sh.Children.Add(_settingsTitle);

            TextBlock xIcon = new TextBlock();
            xIcon.Text = "✕";
            xIcon.FontSize = 12;
            _closeSettingsBtn = CreateIconButton(xIcon, "关闭设置");
            _closeSettingsBtn.HorizontalAlignment = HorizontalAlignment.Right;
            _closeSettingsBtn.Click += delegate { ToggleSettings(false); };
            DockPanel.SetDock(_closeSettingsBtn, Dock.Right);
            sh.Children.Add(_closeSettingsBtn);
            stack.Children.Add(sh);

            // Opacity Slider (0% - 100%)
            DockPanel opHead = new DockPanel();
            opHead.Margin = new Thickness(0, 2, 0, 4);
            TextBlock opLabel = new TextBlock { Text = "背景透明度（翻译文字保持 100% 不透明）", FontSize = 12 };
            DockPanel.SetDock(opLabel, Dock.Left);
            opHead.Children.Add(opLabel);

            _opacityValueText = new TextBlock { Text = "100%", FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(_opacityValueText, Dock.Right);
            opHead.Children.Add(_opacityValueText);
            stack.Children.Add(opHead);

            _opacitySlider = new Slider();
            _opacitySlider.Minimum = 0;
            _opacitySlider.Maximum = 100;
            _opacitySlider.TickFrequency = 1;
            _opacitySlider.IsSnapToTickEnabled = true;
            _opacitySlider.Margin = new Thickness(0, 0, 0, 10);
            _opacitySlider.ValueChanged += OnOpacitySliderChanged;
            stack.Children.Add(_opacitySlider);

            // Provider
            stack.Children.Add(CreateFieldLabel("翻译引擎"));
            _providerCombo = new ComboBox { Margin = new Thickness(0, 2, 0, 8), Height = 28 };
            _providerCombo.Items.Add(new ComboBoxItem { Content = "Google GTX 免费免 Key（429 自动降级）", Tag = "google_gtx" });
            _providerCombo.Items.Add(new ComboBoxItem { Content = "OpenAI 兼容 API / Gemini / Ollama", Tag = "openai_compatible" });
            _providerCombo.SelectionChanged += delegate { SyncAiFieldsVisibility(); };
            stack.Children.Add(_providerCombo);

            // Proxy mode
            stack.Children.Add(CreateFieldLabel("网络代理"));
            _proxyModeCombo = new ComboBox { Margin = new Thickness(0, 2, 0, 8), Height = 28 };
            _proxyModeCombo.Items.Add(new ComboBoxItem { Content = "自动读取 Windows 系统代理", Tag = "system" });
            _proxyModeCombo.Items.Add(new ComboBoxItem { Content = "直连（不使用代理）", Tag = "direct" });
            _proxyModeCombo.Items.Add(new ComboBoxItem { Content = "自定义代理地址", Tag = "custom" });
            _proxyModeCombo.SelectionChanged += delegate { SyncAiFieldsVisibility(); };
            stack.Children.Add(_proxyModeCombo);

            _customProxyPanel = new StackPanel { Visibility = Visibility.Collapsed };
            _customProxyPanel.Children.Add(CreateFieldLabel("自定义代理 URL"));
            _customProxyBox = new TextBox { Margin = new Thickness(0, 2, 0, 8), Padding = new Thickness(6, 4, 6, 4) };
            _customProxyPanel.Children.Add(_customProxyBox);
            stack.Children.Add(_customProxyPanel);

            // AI fields
            _aiFieldsPanel = new StackPanel { Visibility = Visibility.Collapsed };
            _aiFieldsPanel.Children.Add(CreateFieldLabel("API Endpoint"));
            _aiEndpointBox = new TextBox { Margin = new Thickness(0, 2, 0, 8), Padding = new Thickness(6, 4, 6, 4) };
            _aiFieldsPanel.Children.Add(_aiEndpointBox);

            _aiFieldsPanel.Children.Add(CreateFieldLabel("API Key"));
            _aiApiKeyBox = new TextBox { Margin = new Thickness(0, 2, 0, 8), Padding = new Thickness(6, 4, 6, 4) };
            _aiFieldsPanel.Children.Add(_aiApiKeyBox);

            _aiFieldsPanel.Children.Add(CreateFieldLabel("模型名称 (Model)"));
            _aiModelBox = new TextBox { Margin = new Thickness(0, 2, 0, 8), Padding = new Thickness(6, 4, 6, 4) };
            _aiFieldsPanel.Children.Add(_aiModelBox);

            _aiFieldsPanel.Children.Add(CreateFieldLabel("翻译提示词 (System Prompt)"));
            _aiPromptBox = new TextBox
            {
                Margin = new Thickness(0, 2, 0, 8),
                Padding = new Thickness(6, 4, 6, 4),
                TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = true,
                Height = 56
            };
            _aiFieldsPanel.Children.Add(_aiPromptBox);
            stack.Children.Add(_aiFieldsPanel);

            // Buttons
            StackPanel btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
            _testTranslateBtn = new Button { Content = "测试翻译", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand };
            _testTranslateBtn.Style = CreatePillButtonStyle();
            _testTranslateBtn.Click += OnTestTranslateClick;
            btnRow.Children.Add(_testTranslateBtn);

            _saveSettingsBtn = new Button { Content = "保存设置", Padding = new Thickness(12, 5, 12, 5), Cursor = Cursors.Hand };
            _saveSettingsBtn.Style = CreatePrimaryButtonStyle();
            _saveSettingsBtn.Click += OnSaveSettingsClick;
            btnRow.Children.Add(_saveSettingsBtn);

            stack.Children.Add(btnRow);
        }

        private TextBlock CreateFieldLabel(string text)
        {
            TextBlock tb = new TextBlock();
            tb.Text = text;
            tb.FontSize = 11.5;
            tb.Opacity = 0.85;
            tb.Margin = new Thickness(0, 2, 0, 2);
            return tb;
        }

        private void AddResizeThumbs(Grid rootGrid)
        {
            CreateThumb(rootGrid, "left", HorizontalAlignment.Left, VerticalAlignment.Stretch, 6, double.NaN, Cursors.SizeWE, new Thickness(0, 8, 0, 8));
            CreateThumb(rootGrid, "right", HorizontalAlignment.Right, VerticalAlignment.Stretch, 6, double.NaN, Cursors.SizeWE, new Thickness(0, 8, 0, 8));
            CreateThumb(rootGrid, "bottom", HorizontalAlignment.Stretch, VerticalAlignment.Bottom, double.NaN, 6, Cursors.SizeNS, new Thickness(8, 0, 8, 0));
            CreateThumb(rootGrid, "bl", HorizontalAlignment.Left, VerticalAlignment.Bottom, 10, 10, Cursors.SizeNESW, new Thickness(0));
            CreateThumb(rootGrid, "br", HorizontalAlignment.Right, VerticalAlignment.Bottom, 10, 10, Cursors.SizeNWSE, new Thickness(0));
        }

        private void CreateThumb(Grid parent, string edge, HorizontalAlignment ha, VerticalAlignment va, double w, double h, Cursor cursor, Thickness margin)
        {
            Thumb thumb = new Thumb();
            thumb.HorizontalAlignment = ha;
            thumb.VerticalAlignment = va;
            if (!double.IsNaN(w)) thumb.Width = w;
            if (!double.IsNaN(h)) thumb.Height = h;
            thumb.Margin = margin;
            thumb.Cursor = cursor;
            thumb.Opacity = 0.01;
            thumb.Background = Brushes.Transparent;

            thumb.DragDelta += delegate(object s, DragDeltaEventArgs e)
            {
                if (_collapsed) return;
                const double minW = 300;
                const double minH = 260;
                if (edge == "right" || edge == "br")
                {
                    Width = Math.Max(minW, Width + e.HorizontalChange);
                }
                if (edge == "bottom" || edge == "bl" || edge == "br")
                {
                    Height = Math.Max(minH, Height + e.VerticalChange);
                }
                if (edge == "left" || edge == "bl")
                {
                    double newW = Width - e.HorizontalChange;
                    if (newW >= minW)
                    {
                        Left += e.HorizontalChange;
                        Width = newW;
                    }
                }
            };
            thumb.DragCompleted += delegate { PersistWindowBoundsAsync(); };
            parent.Children.Add(thumb);
        }

        private void OnDragAreaMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            try
            {
                DragMove();
                PersistWindowBoundsAsync();
            }
            catch { }
        }

        private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            double dist = _scrollViewer.ScrollableHeight - _scrollViewer.VerticalOffset;
            _autoScroll = dist < 24;
            _scrollLatestBtn.Visibility = _autoScroll ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OnOpacitySliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_suppressUiEvents) return;
            int pct = (int)Math.Round(_opacitySlider.Value);
            _bgOpacity = Math.Max(0.0, Math.Min(1.0, pct / 100.0));
            _opacityValueText.Text = pct + "%";
            ApplyThemeAndOpacity();

            if (_opacitySaveTimer == null)
            {
                _opacitySaveTimer = new DispatcherTimer();
                _opacitySaveTimer.Interval = TimeSpan.FromMilliseconds(220);
                _opacitySaveTimer.Tick += delegate
                {
                    _opacitySaveTimer.Stop();
                    Dictionary<string, object> patch = new Dictionary<string, object>();
                    patch["opacity"] = Math.Round(_bgOpacity, 2);
                    PostConfigAsync(patch);
                };
            }
            _opacitySaveTimer.Stop();
            _opacitySaveTimer.Start();
        }

        private void OnToggleThemeClick(object sender, RoutedEventArgs e)
        {
            _isDark = !_isDark;
            ApplyThemeAndOpacity();
            Dictionary<string, object> patch = new Dictionary<string, object>();
            patch["theme"] = _isDark ? "dark" : "light";
            PostConfigAsync(patch);
        }

        private void OnTogglePinClick(object sender, RoutedEventArgs e)
        {
            _windowMode = (_windowMode == "always_on_top") ? "follow_agy" : "always_on_top";
            ApplyThemeAndOpacity();
            Dictionary<string, object> patch = new Dictionary<string, object>();
            patch["windowMode"] = _windowMode;
            PostConfigAsync(patch);
            ShowToast(_windowMode == "always_on_top" ? "已切换为全局置顶" : "已切换为跟随 Antigravity");
        }

        private void OnToggleCollapseClick(object sender, RoutedEventArgs e)
        {
            SetCollapsed(!_collapsed, true);
        }

        private void SetCollapsed(bool collapse, bool saveRemote)
        {
            if (_collapsed == collapse) return;
            _collapsed = collapse;
            if (_collapsed)
            {
                _expandedWidth = Width;
                _expandedHeight = Height;
                _expandedGrid.Visibility = Visibility.Collapsed;
                _settingsOverlay.Visibility = Visibility.Collapsed;
                _settingsOpen = false;
                _pillBorder.Visibility = Visibility.Visible;
                Width = 180;
                Height = 38;
                _rootBorder.CornerRadius = new CornerRadius(19);
            }
            else
            {
                _pillBorder.Visibility = Visibility.Collapsed;
                _expandedGrid.Visibility = Visibility.Visible;
                Width = Math.Max(300, _expandedWidth);
                Height = Math.Max(260, _expandedHeight);
                _rootBorder.CornerRadius = new CornerRadius(12);
            }
            ApplyThemeAndOpacity();
            if (saveRemote)
            {
                Dictionary<string, object> patch = new Dictionary<string, object>();
                patch["collapsed"] = _collapsed;
                PostConfigAsync(patch);
            }
        }

        private void ToggleSettings(bool open)
        {
            _settingsOpen = open;
            _settingsOverlay.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            if (open) SyncSettingsFormValues();
            ApplyThemeAndOpacity();
        }

        private void SyncSettingsFormValues()
        {
            _suppressUiEvents = true;
            try
            {
                int pct = (int)Math.Round(_bgOpacity * 100.0);
                _opacitySlider.Value = pct;
                _opacityValueText.Text = pct + "%";
                SelectComboByTag(_providerCombo, _provider);
                SelectComboByTag(_proxyModeCombo, _proxyMode);
                _customProxyBox.Text = _customProxy ?? "";
                _aiEndpointBox.Text = _aiEndpoint ?? "";
                _aiApiKeyBox.Text = _aiApiKey ?? "";
                _aiModelBox.Text = _aiModel ?? "";
                _aiPromptBox.Text = _aiSystemPrompt ?? "";
                SyncAiFieldsVisibility();
            }
            finally
            {
                _suppressUiEvents = false;
            }
        }

        private void SyncAiFieldsVisibility()
        {
            string pTag = GetSelectedComboTag(_providerCombo, "google_gtx");
            string xTag = GetSelectedComboTag(_proxyModeCombo, "system");
            _aiFieldsPanel.Visibility = (pTag == "openai_compatible") ? Visibility.Visible : Visibility.Collapsed;
            _customProxyPanel.Visibility = (xTag == "custom") ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnSessionComboChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents) return;
            SessionChoice choice = _sessionCombo.SelectedItem as SessionChoice;
            if (choice == null) return;
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["followLatest"] = choice.FollowLatest;
            body["sessionId"] = choice.Id ?? "";
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { HttpPostJson(_baseUrl + "/api/session", body, 3000); }
                catch { }
            });
        }

        private void OnTestTranslateClick(object sender, RoutedEventArgs e)
        {
            Dictionary<string, object> cfg = ReadSettingsForm();
            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["config"] = cfg;
            _testTranslateBtn.IsEnabled = false;
            _testTranslateBtn.Content = "测试中…";
            ThreadPool.QueueUserWorkItem(delegate
            {
                string msg = "测试失败";
                try
                {
                    Dictionary<string, object> res = HttpPostJson(_baseUrl + "/api/test-translate", payload, 15000);
                    string tr = GetStr(res, "translated");
                    object msObj;
                    string ms = (res != null && res.TryGetValue("elapsedMs", out msObj)) ? Convert.ToString(msObj) : "";
                    msg = "成功 (" + ms + "ms): " + tr;
                }
                catch (Exception ex)
                {
                    msg = "失败: " + ex.Message;
                }
                Dispatcher.BeginInvoke((Action)delegate
                {
                    _testTranslateBtn.IsEnabled = true;
                    _testTranslateBtn.Content = "测试翻译";
                    ShowToast(msg);
                });
            });
        }

        private void OnSaveSettingsClick(object sender, RoutedEventArgs e)
        {
            Dictionary<string, object> cfg = ReadSettingsForm();
            PostConfigAsync(cfg);
            ToggleSettings(false);
            ShowToast("设置已保存");
        }

        private Dictionary<string, object> ReadSettingsForm()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["provider"] = GetSelectedComboTag(_providerCombo, "google_gtx");
            d["proxyMode"] = GetSelectedComboTag(_proxyModeCombo, "system");
            d["customProxy"] = (_customProxyBox.Text ?? "").Trim();
            d["aiEndpoint"] = (_aiEndpointBox.Text ?? "").Trim();
            d["aiApiKey"] = (_aiApiKeyBox.Text ?? "").Trim();
            d["aiModel"] = (_aiModelBox.Text ?? "").Trim();
            d["aiSystemPrompt"] = _aiPromptBox.Text ?? "";
            d["opacity"] = Math.Round(_bgOpacity, 2);
            return d;
        }

        private void ApplyThemeAndOpacity()
        {
            Color bgBase = _isDark ? Color.FromRgb(22, 24, 30) : Color.FromRgb(248, 250, 252);
            Color cardBase = _isDark ? Color.FromRgb(32, 36, 44) : Color.FromRgb(255, 255, 255);
            Color borderBase = _isDark ? Color.FromRgb(58, 64, 78) : Color.FromRgb(218, 224, 232);
            Color textPrimary = _isDark ? Color.FromRgb(243, 244, 246) : Color.FromRgb(24, 28, 36);
            Color textMuted = _isDark ? Color.FromRgb(156, 163, 175) : Color.FromRgb(100, 116, 139);

            // Root container: keep >= 1/255 alpha so mouse wheel & hover still hit-test at 0% opacity
            byte rootA = (byte)Math.Max(1, (int)Math.Round(_bgOpacity * 245.0));
            byte borderA = (byte)Math.Round(_bgOpacity * 165.0);
            if (_isHovered && _bgOpacity < 0.22) borderA = 95;

            _rootBorder.Background = new SolidColorBrush(Color.FromArgb(rootA, bgBase.R, bgBase.G, bgBase.B));
            _rootBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(borderA, borderBase.R, borderBase.G, borderBase.B));
            _pillBorder.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Max(30, (int)rootA), cardBase.R, cardBase.G, cardBase.B));
            _pillTitle.Foreground = new SolidColorBrush(textPrimary);

            // Header & Footer fade when mouse leaves, completely disappear at 0% opacity
            bool showChromeClear = _isHovered || _settingsOpen || _comboOpen;
            double chromeOp = showChromeClear ? 1.0 : _bgOpacity;
            _headerBorder.Opacity = chromeOp;
            _footerBorder.Opacity = chromeOp;
            _scrollViewer.VerticalScrollBarVisibility = (showChromeClear || _bgOpacity >= 0.15)
                ? ScrollBarVisibility.Auto
                : ScrollBarVisibility.Hidden;

            byte chromeBgA = (showChromeClear && _bgOpacity < 0.38)
                ? (byte)215
                : (byte)Math.Round(_bgOpacity * 235.0);
            byte chromeLineA = (byte)Math.Round(Math.Max(showChromeClear ? 0.35 : 0.0, _bgOpacity) * 140.0);

            _headerBorder.Background = new SolidColorBrush(Color.FromArgb(chromeBgA, cardBase.R, cardBase.G, cardBase.B));
            _headerBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(chromeLineA, borderBase.R, borderBase.G, borderBase.B));
            _footerBorder.Background = new SolidColorBrush(Color.FromArgb(chromeBgA, cardBase.R, cardBase.G, cardBase.B));
            _footerBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(chromeLineA, borderBase.R, borderBase.G, borderBase.B));

            SolidColorBrush fgPrimaryBrush = new SolidColorBrush(textPrimary);
            SolidColorBrush fgMutedBrush = new SolidColorBrush(textMuted);

            _sessionCombo.Foreground = fgPrimaryBrush;
            _sessionCombo.Background = new SolidColorBrush(Color.FromArgb(248, cardBase.R, cardBase.G, cardBase.B));
            _sessionCombo.BorderBrush = new SolidColorBrush(borderBase);

            _themeIcon.Text = _isDark ? "☾" : "☀";
            _themeBtn.Foreground = fgPrimaryBrush;
            _pinBtn.Foreground = (_windowMode == "always_on_top")
                ? new SolidColorBrush(Color.FromRgb(59, 130, 246))
                : fgPrimaryBrush;
            _collapseBtn.Foreground = fgPrimaryBrush;
            _settingsBtn.Foreground = fgPrimaryBrush;
            _closeBtn.Foreground = fgPrimaryBrush;
            _pillExpandBtn.Foreground = fgPrimaryBrush;

            _footerModeText.Text = (_windowMode == "always_on_top") ? "全局置顶" : "跟随 AGY";
            _footerModeText.Foreground = (_windowMode == "always_on_top")
                ? new SolidColorBrush(Color.FromRgb(59, 130, 246))
                : fgMutedBrush;
            _footerEngineText.Text = (_provider == "openai_compatible")
                ? ("API · " + (_aiModel ?? "custom"))
                : "Google GTX";
            _footerEngineText.Foreground = fgMutedBrush;
            _footerProxyText.Text = string.IsNullOrEmpty(_proxyUrlText) ? "直连" : ("代理: " + _proxyUrlText);
            _footerProxyText.Foreground = fgMutedBrush;

            _emptyText.Foreground = fgMutedBrush;

            // Settings card always readable
            _settingsCard.Background = new SolidColorBrush(Color.FromArgb(248, cardBase.R, cardBase.G, cardBase.B));
            _settingsCard.BorderBrush = new SolidColorBrush(borderBase);
            _settingsCard.SetValue(TextElement.ForegroundProperty, fgPrimaryBrush);
            _toastBorder.Background = new SolidColorBrush(Color.FromArgb(220, 20, 24, 32));

            // Cards: background & metadata fade, translated text stays 100% opaque
            byte cardA = (byte)Math.Round(_bgOpacity * 242.0);
            byte cardBorderA = (byte)Math.Round(_bgOpacity * 145.0);
            double metaOp = showChromeClear ? 1.0 : _bgOpacity;

            Effect textEffect = null;
            if (_bgOpacity < 0.78)
            {
                DropShadowEffect dse = new DropShadowEffect();
                dse.Color = _isDark ? Colors.Black : Colors.White;
                dse.BlurRadius = 4;
                dse.ShadowDepth = _isDark ? 1.0 : 0.0;
                dse.Opacity = 0.95;
                textEffect = dse;
            }

            foreach (CardViewRefs cv in _cardMap.Values)
            {
                cv.CardBorder.Background = new SolidColorBrush(Color.FromArgb(cardA, cardBase.R, cardBase.G, cardBase.B));
                cv.CardBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(cardBorderA, borderBase.R, borderBase.G, borderBase.B));
                cv.CardHeader.Opacity = metaOp;
                cv.TimeText.Foreground = fgMutedBrush;
                cv.CopyBtn.Foreground = fgMutedBrush;
                cv.RetranslateBtn.Foreground = fgMutedBrush;
                cv.RawWrap.Opacity = cv.RawExpanded ? 1.0 : metaOp;
                cv.RawToggleBtn.Foreground = fgMutedBrush;
                cv.RawContentBox.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Max(160, (int)cardA), bgBase.R, bgBase.G, bgBase.B));
                cv.RawContentText.Foreground = fgMutedBrush;

                foreach (TextBlock tb in cv.TranslationTexts)
                {
                    tb.Opacity = 1.0; // Always 100% opaque
                    tb.Foreground = fgPrimaryBrush;
                    tb.Effect = textEffect;
                }
                if (cv.StatusText != null)
                {
                    cv.StatusText.Opacity = 1.0;
                    cv.StatusText.Foreground = fgMutedBrush;
                    cv.StatusText.Effect = textEffect;
                }
            }
        }

        private void LoadInitialState()
        {
            try
            {
                Dictionary<string, object> state = HttpGetJson(_baseUrl + "/api/state", 3000);
                if (state != null) ApplyInitPayload(state);
            }
            catch { }
        }

        private void ApplyInitPayload(Dictionary<string, object> data)
        {
            Dictionary<string, object> cfg = GetDict(data, "config");
            if (cfg != null) ApplyConfigObj(cfg);

            _proxyUrlText = GetStr(data, "proxyUrl");
            _followLatest = GetBool(data, "followLatest", true);
            _activeSessionId = GetStr(data, "activeSessionId");

            List<Dictionary<string, object>> sess = GetDictList(data, "sessions");
            if (sess != null) UpdateSessionsList(sess);

            List<Dictionary<string, object>> items = GetDictList(data, "items");
            if (items != null) ReplaceAllItems(items);
        }

        private void ApplyConfigObj(Dictionary<string, object> cfg)
        {
            _isDark = (GetStr(cfg, "theme") == "dark");
            _windowMode = (GetStr(cfg, "windowMode") == "always_on_top") ? "always_on_top" : "follow_agy";
            _provider = (GetStr(cfg, "provider") == "openai_compatible") ? "openai_compatible" : "google_gtx";
            _proxyMode = GetStr(cfg, "proxyMode");
            if (string.IsNullOrEmpty(_proxyMode)) _proxyMode = "system";
            _customProxy = GetStr(cfg, "customProxy");
            _aiEndpoint = GetStr(cfg, "aiEndpoint");
            _aiApiKey = GetStr(cfg, "aiApiKey");
            _aiModel = GetStr(cfg, "aiModel");
            _aiSystemPrompt = GetStr(cfg, "aiSystemPrompt");

            double op = GetDouble(cfg, "opacity", 1.0);
            _bgOpacity = Math.Max(0.0, Math.Min(1.0, op));

            if (!_hasWindowBounds)
            {
                Dictionary<string, object> wb = GetDict(cfg, "windowBounds");
                if (wb != null)
                {
                    double x = GetDouble(wb, "x", double.NaN);
                    double y = GetDouble(wb, "y", double.NaN);
                    double w = GetDouble(wb, "width", double.NaN);
                    double h = GetDouble(wb, "height", double.NaN);
                    if (!double.IsNaN(x) && !double.IsNaN(y) && !double.IsNaN(w) && !double.IsNaN(h) && w >= 300 && h >= 260)
                    {
                        double vsL = SystemParameters.VirtualScreenLeft;
                        double vsT = SystemParameters.VirtualScreenTop;
                        double vsR = vsL + SystemParameters.VirtualScreenWidth;
                        double vsB = vsT + SystemParameters.VirtualScreenHeight;
                        if (x >= (vsL - w + 80) && x <= (vsR - 80) && y >= vsT && y <= (vsB - 80))
                        {
                            Left = x;
                            Top = y;
                            Width = w;
                            Height = h;
                            _expandedWidth = w;
                            _expandedHeight = h;
                            _hasWindowBounds = true;
                        }
                    }
                }
            }

            bool wantCollapsed = GetBool(cfg, "collapsed", false);
            if (wantCollapsed != _collapsed) SetCollapsed(wantCollapsed, false);
        }

        private void UpdateSessionsList(List<Dictionary<string, object>> sess)
        {
            _sessions.Clear();
            _sessions.AddRange(sess);

            _suppressUiEvents = true;
            try
            {
                _sessionCombo.Items.Clear();
                string latestTitle = "";
                if (_sessions.Count > 0) latestTitle = GetStr(_sessions[0], "title");
                SessionChoice autoChoice = new SessionChoice
                {
                    Id = "",
                    FollowLatest = true,
                    Label = string.IsNullOrEmpty(latestTitle) ? "自动跟随最新" : ("自动跟随 · " + latestTitle)
                };
                _sessionCombo.Items.Add(autoChoice);

                foreach (Dictionary<string, object> s in _sessions)
                {
                    string id = GetStr(s, "id");
                    string title = GetStr(s, "title");
                    if (string.IsNullOrEmpty(title)) title = id;
                    _sessionCombo.Items.Add(new SessionChoice { Id = id, FollowLatest = false, Label = title });
                }

                if (_followLatest)
                {
                    _sessionCombo.SelectedIndex = 0;
                }
                else
                {
                    int idx = 0;
                    for (int i = 1; i < _sessionCombo.Items.Count; i++)
                    {
                        SessionChoice sc = _sessionCombo.Items[i] as SessionChoice;
                        if (sc != null && sc.Id == _activeSessionId) { idx = i; break; }
                    }
                    _sessionCombo.SelectedIndex = idx;
                }
            }
            finally
            {
                _suppressUiEvents = false;
            }
        }

        private void ReplaceAllItems(List<Dictionary<string, object>> items)
        {
            _items.Clear();
            _cardMap.Clear();
            _cardsPanel.Children.Clear();
            foreach (Dictionary<string, object> item in items)
            {
                AddOrUpdateItem(item);
            }
            _emptyText.Visibility = (_items.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
            ApplyThemeAndOpacity();
            if (_autoScroll) _scrollViewer.ScrollToEnd();
        }

        private void AddOrUpdateItem(Dictionary<string, object> item)
        {
            if (item == null) return;
            string id = GetStr(item, "id");
            if (string.IsNullOrEmpty(id)) return;

            CardViewRefs cv;
            if (!_cardMap.TryGetValue(id, out cv))
            {
                _items.Add(item);
                cv = CreateCardView(item);
                _cardMap[id] = cv;
                _cardsPanel.Children.Add(cv.CardBorder);
            }
            else
            {
                UpdateCardView(cv, item);
            }
            _emptyText.Visibility = (_items.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
        }

        private CardViewRefs CreateCardView(Dictionary<string, object> item)
        {
            CardViewRefs cv = new CardViewRefs();
            cv.Id = GetStr(item, "id");
            cv.TranslationTexts = new List<TextBlock>();
            cv.Data = item;

            cv.CardBorder = new Border();
            cv.CardBorder.CornerRadius = new CornerRadius(10);
            cv.CardBorder.BorderThickness = new Thickness(1);
            cv.CardBorder.Padding = new Thickness(12, 10, 12, 10);
            cv.CardBorder.Margin = new Thickness(0, 0, 0, 8);

            StackPanel root = new StackPanel();
            cv.CardBorder.Child = root;

            // Header
            cv.CardHeader = new DockPanel();
            cv.CardHeader.Margin = new Thickness(0, 0, 0, 6);

            StackPanel left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            cv.TimeText = new TextBlock { FontSize = 11, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(cv.TimeText);

            cv.ToolBadge = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(0, 0, 6, 0), Visibility = Visibility.Collapsed };
            cv.ToolText = new TextBlock { FontSize = 10.5, FontWeight = FontWeights.Medium };
            cv.ToolBadge.Child = cv.ToolText;
            left.Children.Add(cv.ToolBadge);

            DockPanel.SetDock(left, Dock.Left);
            cv.CardHeader.Children.Add(left);

            StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            cv.CopyBtn = CreateMiniActionButton("复制", "复制中文译文");
            cv.CopyBtn.Click += delegate
            {
                string tr = GetStr(cv.Data, "translation");
                if (!string.IsNullOrEmpty(tr))
                {
                    try { Clipboard.SetText(tr); ShowToast("已复制译文"); }
                    catch { }
                }
            };
            right.Children.Add(cv.CopyBtn);

            cv.RetranslateBtn = CreateMiniActionButton("重译", "重新翻译此条");
            cv.RetranslateBtn.Click += delegate { TriggerRetranslate(cv.Id); };
            right.Children.Add(cv.RetranslateBtn);

            DockPanel.SetDock(right, Dock.Right);
            cv.CardHeader.Children.Add(right);
            root.Children.Add(cv.CardHeader);

            // Body
            cv.BodyPanel = new StackPanel();
            root.Children.Add(cv.BodyPanel);

            // Raw toggle
            cv.RawWrap = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            cv.RawToggleBtn = CreateMiniActionButton("▸ 展开英文原文", "查看英文思考原文");
            cv.RawToggleBtn.HorizontalAlignment = HorizontalAlignment.Left;
            cv.RawToggleBtn.Click += delegate
            {
                cv.RawExpanded = !cv.RawExpanded;
                cv.RawToggleBtn.Content = cv.RawExpanded ? "▾ 收起英文原文" : "▸ 展开英文原文";
                cv.RawContentBox.Visibility = cv.RawExpanded ? Visibility.Visible : Visibility.Collapsed;
            };
            cv.RawWrap.Children.Add(cv.RawToggleBtn);

            cv.RawContentBox = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
            cv.RawContentText = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, LineHeight = 17 };
            cv.RawContentBox.Child = cv.RawContentText;
            cv.RawWrap.Children.Add(cv.RawContentBox);

            root.Children.Add(cv.RawWrap);

            UpdateCardView(cv, item);
            return cv;
        }

        private void UpdateCardView(CardViewRefs cv, Dictionary<string, object> item)
        {
            cv.Data = item;
            cv.TimeText.Text = FormatTime(GetStr(item, "createdAt"));

            List<string> tools = GetStringList(item, "tools");
            if (tools.Count > 0)
            {
                cv.ToolBadge.Visibility = Visibility.Visible;
                cv.ToolText.Text = string.Join(" · ", tools.ToArray());
                ApplyToolBadgeColor(cv.ToolBadge, cv.ToolText, tools[0]);
            }
            else
            {
                cv.ToolBadge.Visibility = Visibility.Collapsed;
            }

            cv.RawContentText.Text = GetStr(item, "thinking");

            cv.BodyPanel.Children.Clear();
            cv.TranslationTexts.Clear();
            cv.StatusText = null;
            cv.ActionBtn = null;

            string status = GetStr(item, "status");
            string translation = GetStr(item, "translation");
            string error = GetStr(item, "error");

            if (status == "done" && !string.IsNullOrEmpty(translation))
            {
                string[] paras = translation.Split(new string[] { "\r\n\r\n", "\n\n" }, StringSplitOptions.RemoveEmptyEntries);
                if (paras.Length == 0) paras = new string[] { translation };
                for (int i = 0; i < paras.Length; i++)
                {
                    TextBlock tb = new TextBlock();
                    tb.Text = paras[i].Trim();
                    tb.FontSize = 13.5;
                    tb.LineHeight = 22;
                    tb.TextWrapping = TextWrapping.Wrap;
                    tb.Margin = new Thickness(0, 0, 0, (i < paras.Length - 1) ? 7 : 0);
                    cv.TranslationTexts.Add(tb);
                    cv.BodyPanel.Children.Add(tb);
                }
            }
            else if (status == "idle")
            {
                Button btn = new Button();
                btn.Content = "历史记录 · 点击按需翻译";
                btn.Padding = new Thickness(10, 4, 10, 4);
                btn.FontSize = 12;
                btn.HorizontalAlignment = HorizontalAlignment.Left;
                btn.Cursor = Cursors.Hand;
                btn.Style = CreatePillButtonStyle();
                btn.Click += delegate { TriggerRetranslate(cv.Id); };
                cv.ActionBtn = btn;
                cv.BodyPanel.Children.Add(btn);
            }
            else if (status == "error")
            {
                TextBlock errTb = new TextBlock();
                errTb.Text = "翻译失败: " + (string.IsNullOrEmpty(error) ? "未知错误" : error);
                errTb.FontSize = 12.5;
                errTb.TextWrapping = TextWrapping.Wrap;
                errTb.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                cv.BodyPanel.Children.Add(errTb);

                Button retryBtn = new Button();
                retryBtn.Content = "重试翻译";
                retryBtn.Padding = new Thickness(10, 4, 10, 4);
                retryBtn.FontSize = 12;
                retryBtn.Margin = new Thickness(0, 6, 0, 0);
                retryBtn.HorizontalAlignment = HorizontalAlignment.Left;
                retryBtn.Cursor = Cursors.Hand;
                retryBtn.Style = CreatePillButtonStyle();
                retryBtn.Click += delegate { TriggerRetranslate(cv.Id); };
                cv.BodyPanel.Children.Add(retryBtn);
            }
            else
            {
                TextBlock pendTb = new TextBlock();
                pendTb.Text = "正在翻译思考内容…";
                pendTb.FontSize = 12.5;
                cv.StatusText = pendTb;
                cv.BodyPanel.Children.Add(pendTb);
            }
        }

        private void ApplyToolBadgeColor(Border badge, TextBlock text, string tool)
        {
            string t = (tool ?? "").ToLowerInvariant();
            if (t.Contains("edit") || t.Contains("write") || t.Contains("apply"))
            {
                badge.Background = new SolidColorBrush(Color.FromArgb(40, 245, 158, 11));
                text.Foreground = new SolidColorBrush(Color.FromRgb(217, 119, 6));
            }
            else if (t.Contains("run_command") || t.Contains("check") || t.Contains("powershell"))
            {
                badge.Background = new SolidColorBrush(Color.FromArgb(40, 16, 185, 129));
                text.Foreground = new SolidColorBrush(Color.FromRgb(5, 150, 105));
            }
            else
            {
                badge.Background = new SolidColorBrush(Color.FromArgb(40, 99, 102, 241));
                text.Foreground = new SolidColorBrush(Color.FromRgb(99, 102, 241));
            }
        }

        private void TriggerRetranslate(string id)
        {
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["id"] = id;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { HttpPostJson(_baseUrl + "/api/retranslate", body, 5000); }
                catch { }
            });
        }

        private void StartForegroundWatcher()
        {
            _fgTimer = new DispatcherTimer();
            _fgTimer.Interval = TimeSpan.FromMilliseconds(350);
            _fgTimer.Tick += delegate
            {
                if (_closing || _manualHidden) return;
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;

                if (_windowMode == "always_on_top")
                {
                    if (_isHiddenByFollow)
                    {
                        NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNOACTIVATE);
                        _isHiddenByFollow = false;
                    }
                    if (!Topmost) Topmost = true;
                    return;
                }

                // follow_agy mode
                if (_settingsOpen || _comboOpen)
                {
                    if (_isHiddenByFollow)
                    {
                        NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNOACTIVATE);
                        _isHiddenByFollow = false;
                    }
                    return;
                }

                bool shouldShow = false;
                IntPtr fg = NativeMethods.GetForegroundWindow();
                if (fg != IntPtr.Zero)
                {
                    uint fgPid = 0;
                    NativeMethods.GetWindowThreadProcessId(fg, out fgPid);
                    if (fgPid == _selfPid)
                    {
                        shouldShow = true;
                    }
                    else if (fgPid != 0)
                    {
                        try
                        {
                            Process p = Process.GetProcessById((int)fgPid);
                            string pname = (p.ProcessName ?? "").ToLowerInvariant();
                            if (pname == "antigravity") shouldShow = true;
                        }
                        catch { }
                    }
                }

                if (shouldShow && _isHiddenByFollow)
                {
                    NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNOACTIVATE);
                    _isHiddenByFollow = false;
                }
                else if (!shouldShow && !_isHiddenByFollow)
                {
                    NativeMethods.ShowWindow(hwnd, NativeMethods.SW_HIDE);
                    _isHiddenByFollow = true;
                }
            };
            _fgTimer.Start();
        }

        private void StartSseThread()
        {
            _sseThread = new Thread(delegate()
            {
                while (!_closing)
                {
                    try
                    {
                        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(_baseUrl + "/api/events");
                        req.Method = "GET";
                        req.Timeout = Timeout.Infinite;
                        req.ReadWriteTimeout = Timeout.Infinite;
                        _sseReq = req;

                        using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                        using (Stream stream = resp.GetResponseStream())
                        using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                        {
                            string eventName = "message";
                            StringBuilder dataBuf = new StringBuilder();
                            while (!_closing)
                            {
                                string line = reader.ReadLine();
                                if (line == null) break;
                                if (line.Length == 0)
                                {
                                    if (dataBuf.Length > 0)
                                    {
                                        string ev = eventName;
                                        string jsonText = dataBuf.ToString();
                                        Dispatcher.BeginInvoke((Action)delegate { HandleSseEvent(ev, jsonText); });
                                        dataBuf.Length = 0;
                                    }
                                    eventName = "message";
                                }
                                else if (line.StartsWith("event:"))
                                {
                                    eventName = line.Substring(6).Trim();
                                }
                                else if (line.StartsWith("data:"))
                                {
                                    if (dataBuf.Length > 0) dataBuf.Append('\n');
                                    dataBuf.Append(line.Substring(5).TrimStart());
                                }
                            }
                        }
                    }
                    catch
                    {
                        if (_closing) break;
                        Thread.Sleep(1500);
                    }
                }
            });
            _sseThread.IsBackground = true;
            _sseThread.Start();
        }

        private void HandleSseEvent(string ev, string jsonText)
        {
            if (_closing) return;
            try
            {
                object parsed = _json.DeserializeObject(jsonText);
                if (ev == "init")
                {
                    Dictionary<string, object> dict = parsed as Dictionary<string, object>;
                    if (dict != null)
                    {
                        ApplyInitPayload(dict);
                        ApplyThemeAndOpacity();
                    }
                }
                else if (ev == "sessions_updated")
                {
                    List<Dictionary<string, object>> list = AsDictList(parsed);
                    if (list != null) UpdateSessionsList(list);
                }
                else if (ev == "session_changed")
                {
                    Dictionary<string, object> dict = parsed as Dictionary<string, object>;
                    if (dict != null)
                    {
                        _activeSessionId = GetStr(dict, "activeSessionId");
                        _followLatest = GetBool(dict, "followLatest", true);
                        List<Dictionary<string, object>> items = GetDictList(dict, "items");
                        if (items != null) ReplaceAllItems(items);
                    }
                }
                else if (ev == "items_added")
                {
                    List<Dictionary<string, object>> items = AsDictList(parsed);
                    if (items != null)
                    {
                        foreach (Dictionary<string, object> item in items) AddOrUpdateItem(item);
                        ApplyThemeAndOpacity();
                        if (_autoScroll) _scrollViewer.ScrollToEnd();
                    }
                }
                else if (ev == "item_updated")
                {
                    Dictionary<string, object> item = parsed as Dictionary<string, object>;
                    if (item != null)
                    {
                        AddOrUpdateItem(item);
                        ApplyThemeAndOpacity();
                        if (_autoScroll) _scrollViewer.ScrollToEnd();
                    }
                }
                else if (ev == "config_updated")
                {
                    Dictionary<string, object> dict = parsed as Dictionary<string, object>;
                    if (dict != null)
                    {
                        Dictionary<string, object> cfg = GetDict(dict, "config");
                        if (cfg != null) ApplyConfigObj(cfg);
                        _proxyUrlText = GetStr(dict, "proxyUrl");
                        ApplyThemeAndOpacity();
                    }
                }
            }
            catch { }
        }

        private void PersistWindowBoundsAsync()
        {
            Dictionary<string, object> patch = BuildBoundsPatch();
            if (patch != null) PostConfigAsync(patch);
        }

        private void PersistWindowBoundsSync()
        {
            try
            {
                Dictionary<string, object> patch = BuildBoundsPatch();
                if (patch != null) HttpPostJson(_baseUrl + "/api/config", patch, 1000);
            }
            catch { }
        }

        private Dictionary<string, object> BuildBoundsPatch()
        {
            if (_collapsed) return null;
            if (Width < 300 || Height < 260) return null;
            Dictionary<string, object> wb = new Dictionary<string, object>();
            wb["x"] = (int)Math.Round(Left);
            wb["y"] = (int)Math.Round(Top);
            wb["width"] = (int)Math.Round(Width);
            wb["height"] = (int)Math.Round(Height);
            Dictionary<string, object> patch = new Dictionary<string, object>();
            patch["windowBounds"] = wb;
            return patch;
        }

        private void PostConfigAsync(Dictionary<string, object> patch)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { HttpPostJson(_baseUrl + "/api/config", patch, 3000); }
                catch { }
            });
        }

        private void ShowToast(string msg)
        {
            _toastText.Text = msg ?? "";
            _toastBorder.Visibility = Visibility.Visible;
            if (_toastTimer == null)
            {
                _toastTimer = new DispatcherTimer();
                _toastTimer.Interval = TimeSpan.FromSeconds(2.4);
                _toastTimer.Tick += delegate
                {
                    _toastTimer.Stop();
                    _toastBorder.Visibility = Visibility.Collapsed;
                };
            }
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        // UI helper styles
        private Button CreateIconButton(UIElement content, string tooltip)
        {
            Button btn = new Button();
            btn.Content = content;
            btn.ToolTip = tooltip;
            btn.Width = 26;
            btn.Height = 26;
            btn.Margin = new Thickness(2, 0, 0, 0);
            btn.Cursor = Cursors.Hand;
            btn.Background = Brushes.Transparent;
            btn.BorderThickness = new Thickness(0);
            btn.Style = CreateFlatButtonStyle();
            return btn;
        }

        private Button CreateMiniActionButton(string text, string tooltip)
        {
            Button btn = new Button();
            btn.Content = text;
            btn.ToolTip = tooltip;
            btn.FontSize = 11;
            btn.Padding = new Thickness(5, 1, 5, 1);
            btn.Margin = new Thickness(2, 0, 0, 0);
            btn.Cursor = Cursors.Hand;
            btn.Background = Brushes.Transparent;
            btn.BorderThickness = new Thickness(0);
            btn.Style = CreateFlatButtonStyle();
            return btn;
        }

        private Style CreateFlatButtonStyle()
        {
            Style style = new Style(typeof(Button));
            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            tpl.VisualTree = border;

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(32, 128, 128, 128)), "bd"));
            tpl.Triggers.Add(hover);

            style.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            return style;
        }

        private Style CreatePillButtonStyle()
        {
            Style style = new Style(typeof(Button));
            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(30, 128, 128, 128)));
            border.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(60, 128, 128, 128)));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            tpl.VisualTree = border;

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(55, 128, 128, 128)), "bd"));
            tpl.Triggers.Add(hover);

            style.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            return style;
        }

        private Style CreatePrimaryButtonStyle()
        {
            Style style = new Style(typeof(Button));
            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(59, 130, 246)));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            tpl.VisualTree = border;
            style.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            style.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            return style;
        }

        private Style CreateSlimScrollViewerStyle()
        {
            Style svStyle = new Style(typeof(ScrollViewer));
            ControlTemplate tpl = new ControlTemplate(typeof(ScrollViewer));
            FrameworkElementFactory grid = new FrameworkElementFactory(typeof(Grid));

            FrameworkElementFactory scp = new FrameworkElementFactory(typeof(ScrollContentPresenter));
            scp.SetValue(ScrollContentPresenter.CanContentScrollProperty, new TemplateBindingExtension(ScrollViewer.CanContentScrollProperty));
            grid.AppendChild(scp);

            FrameworkElementFactory vsb = new FrameworkElementFactory(typeof(ScrollBar));
            vsb.Name = "PART_VerticalScrollBar";
            vsb.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            vsb.SetValue(FrameworkElement.WidthProperty, 6.0);
            vsb.SetValue(ScrollBar.ValueProperty, new TemplateBindingExtension(ScrollViewer.VerticalOffsetProperty));
            vsb.SetValue(RangeBase.MaximumProperty, new TemplateBindingExtension(ScrollViewer.ScrollableHeightProperty));
            vsb.SetValue(ScrollBar.ViewportSizeProperty, new TemplateBindingExtension(ScrollViewer.ViewportHeightProperty));
            vsb.SetValue(UIElement.VisibilityProperty, new TemplateBindingExtension(ScrollViewer.ComputedVerticalScrollBarVisibilityProperty));
            vsb.SetValue(FrameworkElement.StyleProperty, CreateSlimScrollBarStyle());
            grid.AppendChild(vsb);

            tpl.VisualTree = grid;
            svStyle.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            return svStyle;
        }

        private Style CreateSlimScrollBarStyle()
        {
            const string xaml =
                "<Style xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" TargetType=\"ScrollBar\">" +
                "<Setter Property=\"Template\">" +
                "<Setter.Value>" +
                "<ControlTemplate TargetType=\"ScrollBar\">" +
                "<Track x:Name=\"PART_Track\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" IsDirectionReversed=\"True\">" +
                "<Track.Thumb>" +
                "<Thumb>" +
                "<Thumb.Template>" +
                "<ControlTemplate TargetType=\"Thumb\">" +
                "<Border CornerRadius=\"3\" Background=\"#5F94A3B8\"/>" +
                "</ControlTemplate>" +
                "</Thumb.Template>" +
                "</Thumb>" +
                "</Track.Thumb>" +
                "</Track>" +
                "</ControlTemplate>" +
                "</Setter.Value>" +
                "</Setter>" +
                "</Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        private Style CreateFlatComboBoxStyle()
        {
            const string xaml =
                "<Style xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" TargetType=\"ComboBox\">" +
                "<Setter Property=\"SnapsToDevicePixels\" Value=\"True\"/>" +
                "<Setter Property=\"Template\">" +
                "<Setter.Value>" +
                "<ControlTemplate TargetType=\"ComboBox\">" +
                "<Grid>" +
                "<ToggleButton x:Name=\"ToggleBtn\" Focusable=\"False\" Cursor=\"Hand\" " +
                "IsChecked=\"{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}\">" +
                "<ToggleButton.Template>" +
                "<ControlTemplate TargetType=\"ToggleButton\">" +
                "<Border x:Name=\"bd\" Background=\"Transparent\" CornerRadius=\"6\" Padding=\"6,0,6,0\">" +
                "<DockPanel LastChildFill=\"True\">" +
                "<TextBlock DockPanel.Dock=\"Right\" Text=\"▾\" FontSize=\"10\" VerticalAlignment=\"Center\" Margin=\"4,0,0,0\" Opacity=\"0.65\"/>" +
                "<ContentPresenter Content=\"{Binding SelectionBoxItem, RelativeSource={RelativeSource AncestorType=ComboBox}}\" " +
                "ContentTemplate=\"{Binding SelectionBoxItemTemplate, RelativeSource={RelativeSource AncestorType=ComboBox}}\" " +
                "VerticalAlignment=\"Center\" HorizontalAlignment=\"Left\"/>" +
                "</DockPanel>" +
                "</Border>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property=\"IsMouseOver\" Value=\"True\">" +
                "<Setter TargetName=\"bd\" Property=\"Background\" Value=\"#18808080\"/>" +
                "</Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate>" +
                "</ToggleButton.Template>" +
                "</ToggleButton>" +
                "<Popup x:Name=\"Popup\" Placement=\"Bottom\" IsOpen=\"{TemplateBinding IsDropDownOpen}\" AllowsTransparency=\"True\" Focusable=\"False\" PopupAnimation=\"Fade\">" +
                "<Border x:Name=\"DropDownBorder\" MinWidth=\"{TemplateBinding ActualWidth}\" MaxHeight=\"260\" Margin=\"0,4,0,0\" " +
                "Background=\"{TemplateBinding Background}\" BorderBrush=\"{TemplateBinding BorderBrush}\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"4\">" +
                "<ScrollViewer VerticalScrollBarVisibility=\"Auto\">" +
                "<StackPanel IsItemsHost=\"True\"/>" +
                "</ScrollViewer>" +
                "</Border>" +
                "</Popup>" +
                "</Grid>" +
                "</ControlTemplate>" +
                "</Setter.Value>" +
                "</Setter>" +
                "</Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        // HTTP & JSON helpers
        private Dictionary<string, object> HttpGetJson(string url, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = timeoutMs;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                string raw = reader.ReadToEnd();
                return _json.DeserializeObject(raw) as Dictionary<string, object>;
            }
        }

        private Dictionary<string, object> HttpPostJson(string url, Dictionary<string, object> body, int timeoutMs)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(_json.Serialize(body ?? new Dictionary<string, object>()));
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.ContentType = "application/json; charset=utf-8";
            req.ContentLength = bytes.Length;
            req.Timeout = timeoutMs;
            using (Stream s = req.GetRequestStream())
            {
                s.Write(bytes, 0, bytes.Length);
            }
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                string raw = reader.ReadToEnd();
                return _json.DeserializeObject(raw) as Dictionary<string, object>;
            }
        }

        private static string GetStr(Dictionary<string, object> d, string key)
        {
            if (d == null) return "";
            object val;
            if (!d.TryGetValue(key, out val) || val == null) return "";
            return Convert.ToString(val);
        }

        private static bool GetBool(Dictionary<string, object> d, string key, bool def)
        {
            if (d == null) return def;
            object val;
            if (!d.TryGetValue(key, out val) || val == null) return def;
            try { return Convert.ToBoolean(val); } catch { return def; }
        }

        private static double GetDouble(Dictionary<string, object> d, string key, double def)
        {
            if (d == null) return def;
            object val;
            if (!d.TryGetValue(key, out val) || val == null) return def;
            try { return Convert.ToDouble(val); } catch { return def; }
        }

        private static Dictionary<string, object> GetDict(Dictionary<string, object> d, string key)
        {
            if (d == null) return null;
            object val;
            if (!d.TryGetValue(key, out val)) return null;
            return val as Dictionary<string, object>;
        }

        private static List<Dictionary<string, object>> GetDictList(Dictionary<string, object> d, string key)
        {
            if (d == null) return null;
            object val;
            if (!d.TryGetValue(key, out val)) return null;
            return AsDictList(val);
        }

        private static List<Dictionary<string, object>> AsDictList(object val)
        {
            ArrayList arr = val as ArrayList;
            if (arr == null)
            {
                object[] objArr = val as object[];
                if (objArr == null) return null;
                List<Dictionary<string, object>> list2 = new List<Dictionary<string, object>>();
                foreach (object o in objArr)
                {
                    Dictionary<string, object> item = o as Dictionary<string, object>;
                    if (item != null) list2.Add(item);
                }
                return list2;
            }
            List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
            foreach (object o in arr)
            {
                Dictionary<string, object> item = o as Dictionary<string, object>;
                if (item != null) list.Add(item);
            }
            return list;
        }

        private static List<string> GetStringList(Dictionary<string, object> d, string key)
        {
            List<string> res = new List<string>();
            if (d == null) return res;
            object val;
            if (!d.TryGetValue(key, out val) || val == null) return res;
            IEnumerable en = val as IEnumerable;
            if (en != null && !(val is string))
            {
                foreach (object o in en)
                {
                    string s = Convert.ToString(o);
                    if (!string.IsNullOrEmpty(s)) res.Add(s);
                }
            }
            return res;
        }

        private static string FormatTime(string iso)
        {
            if (string.IsNullOrEmpty(iso)) return "";
            DateTime dt;
            if (DateTime.TryParse(iso, out dt))
            {
                return dt.ToLocalTime().ToString("HH:mm:ss");
            }
            return "";
        }

        private static void SelectComboByTag(ComboBox cb, string tag)
        {
            for (int i = 0; i < cb.Items.Count; i++)
            {
                ComboBoxItem item = cb.Items[i] as ComboBoxItem;
                if (item != null && Convert.ToString(item.Tag) == tag)
                {
                    cb.SelectedIndex = i;
                    return;
                }
            }
            if (cb.Items.Count > 0) cb.SelectedIndex = 0;
        }

        private static string GetSelectedComboTag(ComboBox cb, string fallback)
        {
            ComboBoxItem item = cb.SelectedItem as ComboBoxItem;
            if (item == null || item.Tag == null) return fallback;
            return Convert.ToString(item.Tag);
        }
    }

    public static class AgyOverlayApp
    {
        [STAThread]
        public static void Run(string baseUrl)
        {
            ServicePointManager.DefaultConnectionLimit = 16;
            Application app = Application.Current ?? new Application();
            AgyOverlayWindow win = new AgyOverlayWindow(baseUrl);
            app.Run(win);
        }
    }
}
