// Photo Viewer - .NET Framework 4.8 (built into Windows 10/11), WPF, built with the C# compiler that ships with Windows.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

[assembly: AssemblyTitle("Photo Viewer")]
[assembly: AssemblyProduct("Photo Viewer")]
[assembly: AssemblyCompany("Mostakim Alam")]
[assembly: AssemblyCopyright("Developed by Mostakim Alam")]

namespace PhotoViewer
{
    static class Program
    {
        public static AppSettings Settings;
        public static string Version
        {
            get { Version v = Assembly.GetExecutingAssembly().GetName().Version; return v.Major + "." + v.Minor; }
        }

        [STAThread]
        static int Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Crash(e.ExceptionObject as Exception);
            Settings = AppSettings.Load();
            Theme.Load();

            var app = new Application();
            // tasks started while the window is built (before app.Run) come back to this thread
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            app.DispatcherUnhandledException += (s, e) => { Crash(e.Exception); e.Handled = true; };
            app.Resources = Theme.Resources();

            string file = args.FirstOrDefault(a => !a.StartsWith("--") && File.Exists(a));
            var w = new MainWindow(file);
            app.Run(w);
            return 0;
        }

        static void Crash(Exception ex)
        {
            if (ex == null) return;
            try
            {
                Directory.CreateDirectory(AppSettings.Folder);
                File.AppendAllText(Path.Combine(AppSettings.Folder, "crash.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + Version + "\r\n" + ex + "\r\n\r\n");
            }
            catch { }
        }
    }

    /// Everything the app remembers between runs: %LocalAppData%\PhotoViewer\settings.json
    /// (same file and names as the earlier versions, so nothing is lost on update).
    public sealed class AppSettings
    {
        public List<string> Folders = new List<string>();
        public bool FoldersInitialized;
        public List<string> Favorites = new List<string>();
        public string Sort = "DateDesc";               // DateDesc, DateAsc, Name
        public int WinX = -1, WinY = -1, WinW = 1180, WinH = 760;
        public bool WinMax;
        public bool InfoPanelOpen;
        public int SlideshowSeconds = 5;
        public bool SlideshowShuffle;
        public bool SlideshowLoop = true;
        public bool ConfirmOverwrite = true;
        public bool ConfirmDelete = true;
        public string WheelAction = "Scroll";          // Scroll: wheel zooms; Navigate: wheel goes to next / previous
        public string DefaultZoom = "Fit";             // Fit or Actual
        public bool ShowFilmstrip = true;
        public bool AutoHideControls;
        public string ThemeMode = "System";            // System, Light, Dark
        public bool EnableGallery = true, EnableEditor = true, EnableSlideshow = true, EnableInfoPanel = true, EnableFavorites = true;

        public static string Folder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhotoViewer"); } }
        static string FilePath { get { return Path.Combine(Folder, "settings.json"); } }

        public static AppSettings Load()
        {
            var s = new AppSettings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(FilePath));
                if (d == null) return s;
                s.Folders = List(d, "Folders"); s.Favorites = List(d, "Favorites");
                s.FoldersInitialized = Bool(d, "FoldersInitialized", false);
                s.Sort = Str(d, "Sort", "DateDesc");
                s.InfoPanelOpen = Bool(d, "InfoPanelOpen", false);
                s.SlideshowSeconds = Int(d, "SlideshowSeconds", 5);
                s.SlideshowShuffle = Bool(d, "SlideshowShuffle", false);
                s.SlideshowLoop = Bool(d, "SlideshowLoop", true);
                s.ConfirmOverwrite = Bool(d, "ConfirmOverwrite", true);
                s.ConfirmDelete = Bool(d, "ConfirmDelete", true);
                s.WheelAction = Str(d, "WheelAction", "Scroll");
                s.DefaultZoom = Str(d, "DefaultZoom", "Fit");
                s.ShowFilmstrip = Bool(d, "ShowFilmstrip", true);
                s.AutoHideControls = Bool(d, "AutoHideControls", false);
                s.ThemeMode = Str(d, "ThemeMode", "System");
                s.EnableGallery = Bool(d, "EnableGallery", true);
                s.EnableEditor = Bool(d, "EnableEditor", true);
                s.EnableSlideshow = Bool(d, "EnableSlideshow", true);
                s.EnableInfoPanel = Bool(d, "EnableInfoPanel", true);
                s.EnableFavorites = Bool(d, "EnableFavorites", true);
                object w;
                if (d.TryGetValue("Window", out w) && w is Dictionary<string, object>)
                {
                    var wd = (Dictionary<string, object>)w;
                    s.WinX = Int(wd, "X", -1); s.WinY = Int(wd, "Y", -1);
                    s.WinW = Int(wd, "Width", 1180); s.WinH = Int(wd, "Height", 760);
                    s.WinMax = Bool(wd, "Maximized", false);
                }
            }
            catch { }   // a broken file: start fresh rather than fail
            return s;
        }

        public void Save()
        {
            try
            {
                var d = new Dictionary<string, object>();
                d["Folders"] = Folders; d["FoldersInitialized"] = FoldersInitialized; d["Favorites"] = Favorites; d["Sort"] = Sort;
                d["Window"] = new Dictionary<string, object> { { "X", WinX }, { "Y", WinY }, { "Width", WinW }, { "Height", WinH }, { "Maximized", WinMax } };
                d["InfoPanelOpen"] = InfoPanelOpen; d["SlideshowSeconds"] = SlideshowSeconds; d["SlideshowShuffle"] = SlideshowShuffle;
                d["SlideshowLoop"] = SlideshowLoop; d["ConfirmOverwrite"] = ConfirmOverwrite; d["ConfirmDelete"] = ConfirmDelete;
                d["WheelAction"] = WheelAction; d["DefaultZoom"] = DefaultZoom; d["ShowFilmstrip"] = ShowFilmstrip;
                d["AutoHideControls"] = AutoHideControls; d["ThemeMode"] = ThemeMode;
                d["EnableGallery"] = EnableGallery; d["EnableEditor"] = EnableEditor; d["EnableSlideshow"] = EnableSlideshow;
                d["EnableInfoPanel"] = EnableInfoPanel; d["EnableFavorites"] = EnableFavorites;
                Directory.CreateDirectory(Folder);
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(d));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
            }
            catch { }
        }

        public static List<string> DefaultFolders()
        {
            var list = new List<string>();
            string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            if (Directory.Exists(pictures)) list.Add(pictures);
            if (Directory.Exists(downloads)) list.Add(downloads);
            return list;
        }

        static List<string> List(Dictionary<string, object> d, string k)
        {
            object v; var r = new List<string>();
            if (d.TryGetValue(k, out v) && v is System.Collections.IEnumerable && !(v is string))
                foreach (object o in (System.Collections.IEnumerable)v) if (o != null) r.Add(o.ToString());
            return r;
        }
        static bool Bool(Dictionary<string, object> d, string k, bool def) { object v; return d.TryGetValue(k, out v) && v is bool ? (bool)v : def; }
        static int Int(Dictionary<string, object> d, string k, int def) { object v; try { return d.TryGetValue(k, out v) && v != null ? Convert.ToInt32(v) : def; } catch { return def; } }
        static string Str(Dictionary<string, object> d, string k, string def) { object v; return d.TryGetValue(k, out v) && v is string ? (string)v : def; }
    }

    /// Colours and control styles, light or dark (follows Windows unless chosen in Settings).
    static class Theme
    {
        public static bool Dark;
        public static Color Bg, Bar, Card, Hover, Press, Line, Text, Sub, Accent, AccentText, Photo;

        public static void Load()
        {
            string m = Program.Settings.ThemeMode;
            Dark = m == "Dark" || (m != "Light" && SystemDark());
            if (Dark)
            {
                Bg = C(0x202020); Bar = C(0x202020); Card = C(0x2b2b2b); Hover = C(0x383838); Press = C(0x454545);
                Line = C(0x3a3a3a); Text = C(0xf2f2f2); Sub = C(0xa8a8a8); Accent = C(0x4cc2ff); AccentText = C(0x002233); Photo = C(0x1a1a1a);
            }
            else
            {
                Bg = C(0xf3f3f3); Bar = C(0xf3f3f3); Card = C(0xffffff); Hover = C(0xe6e6e6); Press = C(0xd9d9d9);
                Line = C(0xdcdcdc); Text = C(0x1b1b1b); Sub = C(0x5f5f5f); Accent = C(0x005fb8); AccentText = C(0xffffff); Photo = C(0xebebeb);
            }
        }

        static bool SystemDark()
        {
            try { return Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1)) == 0; }
            catch { return false; }
        }

        public static Color C(int v) { return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v); }
        public static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        public const string Icons = "Segoe Fluent Icons, Segoe MDL2 Assets";

        /// Styles for buttons, boxes, lists and sliders, made once at start.
        public static ResourceDictionary Resources()
        {
            string x = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <SolidColorBrush x:Key='Bg' Color='{Bg}'/><SolidColorBrush x:Key='Bar' Color='{Bar}'/><SolidColorBrush x:Key='Card' Color='{Card}'/>
  <SolidColorBrush x:Key='Hover' Color='{Hover}'/><SolidColorBrush x:Key='Press' Color='{Press}'/><SolidColorBrush x:Key='Line' Color='{Line}'/>
  <SolidColorBrush x:Key='Text' Color='{Text}'/><SolidColorBrush x:Key='Sub' Color='{Sub}'/><SolidColorBrush x:Key='Accent' Color='{Accent}'/>
  <SolidColorBrush x:Key='AccentText' Color='{AccentText}'/><SolidColorBrush x:Key='Photo' Color='{Photo}'/>

  <Style TargetType='ToolTip'>
    <Setter Property='Background' Value='{StaticResource Card}'/><Setter Property='Foreground' Value='{StaticResource Text}'/>
    <Setter Property='BorderBrush' Value='{StaticResource Line}'/><Setter Property='Padding' Value='8,4'/>
  </Style>

  <!-- flat button: icon or text, rounded, hover and press tints -->
  <Style x:Key='Flat' TargetType='Button'>
    <Setter Property='HorizontalContentAlignment' Value='Center'/><Setter Property='Foreground' Value='{StaticResource Text}'/><Setter Property='Background' Value='Transparent'/>
    <Setter Property='Padding' Value='10,6'/><Setter Property='Cursor' Value='Hand'/><Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='6' Padding='{TemplateBinding Padding}'>
        <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{StaticResource Hover}'/></Trigger>
        <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Background' Value='{StaticResource Press}'/></Trigger>
        <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.4'/></Trigger>
      </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='AccentButton' TargetType='Button' BasedOn='{StaticResource Flat}'>
    <Setter Property='Background' Value='{StaticResource Accent}'/><Setter Property='Foreground' Value='{StaticResource AccentText}'/>
    <Setter Property='FontWeight' Value='SemiBold'/><Setter Property='Padding' Value='16,7'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='6' Padding='{TemplateBinding Padding}'>
        <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.9'/></Trigger>
        <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.8'/></Trigger>
        <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.4'/></Trigger>
      </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
  </Style>
  <!-- card button (a light box) -->
  <Style x:Key='CardButton' TargetType='Button' BasedOn='{StaticResource Flat}'>
    <Setter Property='Background' Value='{StaticResource Card}'/><Setter Property='BorderBrush' Value='{StaticResource Line}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{StaticResource Line}' BorderThickness='1' CornerRadius='6' Padding='{TemplateBinding Padding}'>
        <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{StaticResource Hover}'/></Trigger>
        <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Background' Value='{StaticResource Press}'/></Trigger>
        <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.4'/></Trigger>
      </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
  </Style>
  <!-- round button over the photo (previous / next) -->
  <Style x:Key='Round' TargetType='Button'>
    <Setter Property='Foreground' Value='{StaticResource Text}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='b' Width='44' Height='44' CornerRadius='22' Background='{StaticResource Card}' Opacity='0.85' BorderBrush='{StaticResource Line}' BorderThickness='1'>
        <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='1'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>

  <Style TargetType='TextBox'>
    <Setter Property='Background' Value='{StaticResource Card}'/><Setter Property='Foreground' Value='{StaticResource Text}'/>
    <Setter Property='BorderBrush' Value='{StaticResource Line}'/><Setter Property='CaretBrush' Value='{StaticResource Text}'/>
    <Setter Property='Padding' Value='8,5'/><Setter Property='VerticalContentAlignment' Value='Center'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'>
      <Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='6'>
        <ScrollViewer x:Name='PART_ContentHost' Margin='{TemplateBinding Padding}' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='{StaticResource Accent}'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>

  <!-- on / off switch -->
  <Style x:Key='Switch' TargetType='CheckBox'>
    <Setter Property='Foreground' Value='{StaticResource Text}'/><Setter Property='Cursor' Value='Hand'/><Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
      <Grid Background='Transparent'><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
        <ContentPresenter VerticalAlignment='Center' Margin='0,0,16,0'/>
        <Border x:Name='track' Grid.Column='1' Width='40' Height='20' CornerRadius='10' BorderThickness='1' BorderBrush='{StaticResource Sub}' Background='Transparent'>
          <Ellipse x:Name='knob' Width='12' Height='12' Fill='{StaticResource Sub}' HorizontalAlignment='Left' Margin='4,0,0,0'/></Border></Grid>
      <ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'>
        <Setter TargetName='track' Property='Background' Value='{StaticResource Accent}'/><Setter TargetName='track' Property='BorderBrush' Value='{StaticResource Accent}'/>
        <Setter TargetName='knob' Property='Fill' Value='{StaticResource AccentText}'/><Setter TargetName='knob' Property='HorizontalAlignment' Value='Right'/>
        <Setter TargetName='knob' Property='Margin' Value='0,0,4,0'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>

  <Style TargetType='ComboBox'>
    <Setter Property='Foreground' Value='{StaticResource Text}'/><Setter Property='FocusVisualStyle' Value='{x:Null}'/><Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBox'>
      <Grid>
        <ToggleButton IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}' Focusable='False'>
          <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'>
            <Border x:Name='b' Background='{StaticResource Card}' BorderBrush='{StaticResource Line}' BorderThickness='1' CornerRadius='6'>
              <TextBlock Text='&#xE70D;' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' FontSize='10' HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,10,0' Foreground='{StaticResource Sub}'/></Border>
            <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{StaticResource Hover}'/></Trigger></ControlTemplate.Triggers>
          </ControlTemplate></ToggleButton.Template></ToggleButton>
        <ContentPresenter IsHitTestVisible='False' Content='{TemplateBinding SelectionBoxItem}' Margin='10,6,30,6' VerticalAlignment='Center'/>
        <Popup IsOpen='{TemplateBinding IsDropDownOpen}' Placement='Bottom' AllowsTransparency='True' Focusable='False' PopupAnimation='Fade'>
          <Border Background='{StaticResource Card}' BorderBrush='{StaticResource Line}' BorderThickness='1' CornerRadius='6' Padding='4' MinWidth='{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}'>
            <ScrollViewer MaxHeight='320'><ItemsPresenter/></ScrollViewer></Border></Popup>
      </Grid></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='ComboBoxItem'>
    <Setter Property='Foreground' Value='{StaticResource Text}'/><Setter Property='Padding' Value='10,6'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBoxItem'>
      <Border x:Name='b' Background='Transparent' CornerRadius='4' Padding='{TemplateBinding Padding}'><ContentPresenter/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsHighlighted' Value='True'><Setter TargetName='b' Property='Background' Value='{StaticResource Hover}'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>

  <Style TargetType='ContextMenu'>
    <Setter Property='Background' Value='{StaticResource Card}'/><Setter Property='Foreground' Value='{StaticResource Text}'/>
    <Setter Property='BorderBrush' Value='{StaticResource Line}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ContextMenu'>
      <Border Background='{StaticResource Card}' BorderBrush='{StaticResource Line}' BorderThickness='1' CornerRadius='6' Padding='4'><StackPanel IsItemsHost='True'/></Border>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='MenuItem'>
    <Setter Property='Foreground' Value='{StaticResource Text}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='MenuItem'>
      <Border x:Name='b' Background='Transparent' CornerRadius='4' Padding='12,7'><ContentPresenter ContentSource='Header'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsHighlighted' Value='True'><Setter TargetName='b' Property='Background' Value='{StaticResource Hover}'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>

  <Style TargetType='Slider'>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Slider'>
      <Grid Height='24'>
        <Border Height='4' CornerRadius='2' Background='{StaticResource Line}' VerticalAlignment='Center'/>
        <Track x:Name='PART_Track' VerticalAlignment='Center'>
          <Track.DecreaseRepeatButton><RepeatButton Command='Slider.DecreaseLarge' Opacity='0' Focusable='False'/></Track.DecreaseRepeatButton>
          <Track.IncreaseRepeatButton><RepeatButton Command='Slider.IncreaseLarge' Opacity='0' Focusable='False'/></Track.IncreaseRepeatButton>
          <Track.Thumb><Thumb Width='18' Height='18'><Thumb.Template><ControlTemplate>
            <Ellipse Fill='{StaticResource Accent}' Stroke='{StaticResource Card}' StrokeThickness='3'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
        </Track></Grid>
    </ControlTemplate></Setter.Value></Setter>
  </Style>

  <!-- thin scroll bars in the theme's colours, no arrow buttons -->
  <Style x:Key='BarThumb' TargetType='Thumb'>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Thumb'>
      <Border x:Name='t' Background='{StaticResource Sub}' CornerRadius='3' Opacity='0.55'/>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='t' Property='Opacity' Value='0.85'/></Trigger>
        <Trigger Property='IsDragging' Value='True'><Setter TargetName='t' Property='Opacity' Value='1'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='BarPage' TargetType='RepeatButton'>
    <Setter Property='Focusable' Value='False'/><Setter Property='IsTabStop' Value='False'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='ScrollBar'>
    <Setter Property='Background' Value='Transparent'/><Setter Property='Width' Value='10'/><Setter Property='MinWidth' Value='10'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
      <Grid Background='Transparent'><Track x:Name='PART_Track' IsDirectionReversed='True' Margin='2,4'>
        <Track.DecreaseRepeatButton><RepeatButton Style='{StaticResource BarPage}' Command='ScrollBar.PageUpCommand'/></Track.DecreaseRepeatButton>
        <Track.IncreaseRepeatButton><RepeatButton Style='{StaticResource BarPage}' Command='ScrollBar.PageDownCommand'/></Track.IncreaseRepeatButton>
        <Track.Thumb><Thumb Style='{StaticResource BarThumb}' MinHeight='24'/></Track.Thumb>
      </Track></Grid>
    </ControlTemplate></Setter.Value></Setter>
    <Style.Triggers><Trigger Property='Orientation' Value='Horizontal'>
      <Setter Property='Width' Value='Auto'/><Setter Property='MinWidth' Value='0'/><Setter Property='Height' Value='10'/><Setter Property='MinHeight' Value='10'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
        <Grid Background='Transparent'><Track x:Name='PART_Track' IsDirectionReversed='False' Margin='4,2'>
          <Track.DecreaseRepeatButton><RepeatButton Style='{StaticResource BarPage}' Command='ScrollBar.PageLeftCommand'/></Track.DecreaseRepeatButton>
          <Track.IncreaseRepeatButton><RepeatButton Style='{StaticResource BarPage}' Command='ScrollBar.PageRightCommand'/></Track.IncreaseRepeatButton>
          <Track.Thumb><Thumb Style='{StaticResource BarThumb}' MinWidth='24'/></Track.Thumb>
        </Track></Grid>
      </ControlTemplate></Setter.Value></Setter>
    </Trigger></Style.Triggers>
  </Style>
  <Style TargetType='ProgressBar'>
    <Setter Property='Background' Value='Transparent'/><Setter Property='BorderBrush' Value='Transparent'/><Setter Property='BorderThickness' Value='0'/>
    <Setter Property='Foreground' Value='{StaticResource Accent}'/>
  </Style>
  <Style TargetType='ListBox'><Setter Property='Background' Value='Transparent'/><Setter Property='BorderThickness' Value='0'/></Style>
</ResourceDictionary>";
            foreach (var f in typeof(Theme).GetFields())
                if (f.FieldType == typeof(Color)) x = x.Replace("{" + f.Name + "}", ((Color)f.GetValue(null)).ToString());
            return (ResourceDictionary)XamlReader.Parse(x);
        }
    }
}
