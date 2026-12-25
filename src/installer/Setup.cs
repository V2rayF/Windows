using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Shape = System.Windows.Shapes.Path;

[assembly: AssemblyCompany("V2rayF contributors")]
[assembly: AssemblyProduct("V2rayF")]
[assembly: AssemblyVersion(Installer.Version)]
[assembly: AssemblyInformationalVersion(Installer.Version)]
#if REMOVE
[assembly: AssemblyTitle("Uninstall V2rayF")]
#else
[assembly: AssemblyTitle("V2rayF Setup")]
#endif

internal class Wizard
{
    readonly Grid view;
    readonly Window host;
    readonly bool remove;
    bool upgrade, machine, personalShortcut, machineShortcut, wantService = true;
    string personalFolder;
    readonly string personalInstall, machineInstall;
    bool fa, busy, done, light;
    int percent;
    string folder, failure;
    T Get<T>(string name) where T:FrameworkElement => (T)view.FindName(name);
    string L(string en,string persian) => fa ? persian : en;
    Button Button(string name) => Get<Button>(name);
    CheckBox Check(string name) => Get<CheckBox>(name);
    void Text(string name,string text) => Get<TextBlock>(name).Text = text;
    TextBox Location => Get<TextBox>("Folder");

    internal Wizard(bool uninstall, string previous, bool persian)
    {
        remove = uninstall;
        machine = string.Equals(previous, Installer.MachinePath, StringComparison.OrdinalIgnoreCase);
        personalInstall = machine ? Installer.Existing : previous;
        machineInstall = machine ? previous : Installer.MachineExisting;
        personalFolder = personalInstall ?? Installer.DefaultPath;
        upgrade = !remove && previous != null;
        fa = persian;
        folder = previous ?? Installer.DefaultPath;
        using (var stream = Installer.Resource("View")) view = (Grid)XamlReader.Load(stream);
        var logo = new BitmapImage();
        using (var img = Installer.Resource("Logo")) {
            logo.BeginInit();
            logo.CacheOption = BitmapCacheOption.OnLoad;
            logo.StreamSource = img;
            logo.EndInit();
            logo.Freeze();
        }
        Get<Image>("Logo").Source = logo;
        if (!remove) view.Height = 590;
        var area = SystemParameters.WorkArea;
        // Size the outside of the custom frame directly. SizeToContent reserves the
        // standard Windows caption and borders before WindowChrome removes them.
        double scale = Math.Min(1, Math.Min(area.Width / view.Width, area.Height / view.Height));
        host = new Window {
            Content = new Viewbox { Child = view, Stretch=Stretch.Uniform, StretchDirection=StretchDirection.DownOnly },
            WindowStyle = WindowStyle.None, Width = view.Width * scale, Height = view.Height * scale,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.CanMinimize,
            Background = Brushes.Transparent, Icon = logo, UseLayoutRounding=true
        };
        // Keep native dragging, the system menu and keyboard operations in the custom title bar.
        WindowChrome.SetWindowChrome(host,new WindowChrome {
            CaptionHeight=56, ResizeBorderThickness=new Thickness(0), GlassFrameThickness=new Thickness(0),
            CornerRadius=new CornerRadius(0), UseAeroCaptionButtons=false
        });
        WindowChrome.SetIsHitTestVisibleInChrome(Get<StackPanel>("Languages"),true);
        WindowChrome.SetIsHitTestVisibleInChrome(Get<StackPanel>("SystemButtons"),true);
        Button("Close").Click += (_,__) => host.Close();
        Button("Minimize").Click += (_,__) => host.WindowState=WindowState.Minimized;
        Button("MinimizeProgress").Click += (_,__) => host.WindowState=WindowState.Minimized;
        Button("Theme").Click += (_,__) => { light = !light; ApplyTheme(); Update(); };
        Button("English").Click += (_,__) => { fa=false; Update(); };
        Button("Persian").Click += (_,__) => { fa=true; Update(); };
        Get<TextBlock>("Details").MaxHeight=96;
        Get<Border>("Bar").SizeChanged += (_,__) => ProgressView();
        Text("Version",Installer.Version);
        ApplyTheme();
        if (!remove) {
            personalShortcut = personalInstall != null && Installer.OwnLink(Installer.Desktop, Path.Combine(personalInstall,Installer.App));
            machineShortcut = machineInstall != null && Installer.OwnLink(Installer.CommonDesktop, Path.Combine(Installer.MachinePath,Installer.App));
            Button("Personal").Click += (_,__) => SelectScope(false);
            Button("Everyone").Click += (_,__) => SelectScope(true);
            LoadScope();
        } else Location.Text = folder;
        Check("Launch").IsChecked = false;
        host.Closing += (_, e) => e.Cancel = busy;
        host.PreviewKeyDown += (_, e) => { if (!busy && e.Key == Key.Escape) host.Close(); };
        Button("Browse").Click += (_, __) => {
            try {
                var place=FolderPicker.Select(new System.Windows.Interop.WindowInteropHelper(host).Handle,
                    L("Choose a parent folder for V2rayF","پوشهٔ اصلی برای نصب V2rayF را انتخاب کنید"),
                    L("Select folder","انتخاب پوشه"));
                if (place != null) Location.Text=place;
            } catch (Exception ex) { failure=ex.Message; Update(); }
        };
        Button("Cancel").Click += (_, __) => host.Close();
        Button("Action").Click += async (_, __) => {
            if (busy) return;
            if (failure != null) {
                failure=null;
                Update();
                if (!remove && !upgrade) Location.Focus();
                return;
            }
            if (done) {
                if (!remove && Check("Launch").IsChecked == true) {
                    try {
                        Process.Start(new ProcessStartInfo(Path.Combine(folder,Installer.App)) { WorkingDirectory=folder, UseShellExecute=false });
                    } catch (Exception ex) { Error(ex); }
                }
                host.Close();
                return;
            }
            try {
                folder = Installer.Normalize(Location.Text);
                bool shortcut = Check("Desktop").IsChecked == true;
                bool service = machine && !remove && Check("Service").IsChecked == true;
                percent = 0;
                var progress = new Progress<int>(value => {
                    if (!busy) return;
                    percent = Math.Max(0,Math.Min(100,value));
                    ProgressView();
                });
                busy = true;
                Update();
                if (machine) {
                    if (!await Task.Run(() => Elevate(shortcut,service))) return;
                } else await Task.Run(() => Installer.Execute(folder,remove,shortcut,((IProgress<int>)progress).Report));
                done = true;
            }
            catch (Exception ex) { failure=ex.Message; }
            finally { busy = false; Update(); }
        };
        Update();
    }
    void SelectScope(bool everyone)
    {
        if (busy || remove || machine == everyone) return;
        if (machine) {
            machineShortcut = Check("Desktop").IsChecked == true;
            wantService = Check("Service").IsChecked == true;
        } else {
            personalShortcut = Check("Desktop").IsChecked == true;
            personalFolder = Location.Text;
        }
        machine = everyone;
        LoadScope();
        Update();
    }

    void LoadScope()
    {
        upgrade = (machine ? machineInstall : personalInstall) != null;
        folder = machine ? Installer.MachinePath : personalFolder;
        Location.Text = folder;
        Location.IsReadOnly = machine || upgrade;
        Button("Browse").Visibility = Show(!Location.IsReadOnly);
        Check("Desktop").IsChecked = machine ? machineShortcut : personalShortcut;
        Check("Service").IsChecked = machine && (wantService || Installer.SharedService);
        Check("Service").IsEnabled = machine && !Installer.SharedService;
        Check("Service").Visibility = Show(machine);
    }

    // Only the worker gets administrator rights. The Finish action remains in
    // the original user's wizard even when another admin supplied credentials.
    bool Elevate(bool shortcut, bool service)
    {
        var file = Installer.Bundle.Location;
        using var locked = File.OpenRead(file);
        try {
            var args = "/machine " + (shortcut ? "1" : "0") + (service ? "1" : "0");
            using var worker = Process.Start(new ProcessStartInfo(file,args) {
                UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory
            });
            worker.WaitForExit();
            if (worker.ExitCode == 0) return true;
            throw new IOException(worker.ExitCode switch {
                2 => "Exit V2rayF from the tray in every Windows session first.",
                3 => "A different network service is installed. Remove it from its owning app first or deselect the service.",
                4 => "Network service operation failed. Check the service and retry setup.",
                5 => "Administrator approval and a protected Program Files folder are required.",
                6 => "At least 400 MiB of free space is required.",
                7 => "A different installation occupies the destination. Check the folder and shortcuts.",
                _ => "All-users setup could not finish. Close other installers and check Program Files."
            });
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { return false; }
    }

    static int RunWorker(string[] args, bool uninstall)
    {
        if (args.Length != 2 || args[1].Length != 2 || args[1].Any(c => c != '0' && c != '1')) return 87;
        try {
            Installer.Machine(uninstall, args[1][0] == '1', args[1][1] == '1', _ => { });
            return 0;
        } catch (UnauthorizedAccessException) { return 5; }
        catch (Exception ex) {
            if (ex.Message.StartsWith("Exit V2rayF")) return 2;
            if (ex.Message.StartsWith("A different network")) return 3;
            if (ex.Message.StartsWith("Network service")) return 4;
            if (ex.Message.StartsWith("At least 400")) return 6;
            if (ex.Message.StartsWith("Choose an empty") || ex.Message.StartsWith("An unrelated")) return 7;
            return 1;
        }
    }

    void Error(Exception ex) => MessageBox.Show(host,ex.Message,host.Title,MessageBoxButton.OK,MessageBoxImage.Warning);
    Brush Ink(string name) => (Brush)view.Resources[name];
    static Visibility Show(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;
    void ApplyTheme()
    {
        // The build embeds the same light/dark brush pairs as the Avalonia client.
        using var colors = new StreamReader(Installer.Resource("Palette"));
        while (colors.ReadLine() is string line) {
            var fields = line.Split(' ');
            view.Resources[fields[0]] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(fields[light ? 1 : 2]));
        }
        host.Background = Ink("Canvas");
        Get<Shape>("Sun").Visibility = Show(!light);
        Get<Shape>("Moon").Visibility = Show(light);
    }
    void Caption(string name,string label)
    {
        Button(name).ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(Button(name),label);
    }
    void Segment(string name,bool active)
    {
        var control=Button(name);
        control.Background = active ? Ink("Action") : Brushes.Transparent;
        control.Foreground = active ? Brushes.White : Ink("Label");
        control.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
    }
    void ProgressView()
    {
        if (!busy) return;
        Get<Border>("Fill").Width=Get<Border>("Bar").ActualWidth * percent/100.0;
        Text("Percent",percent.ToString(CultureInfo.InvariantCulture)+"%");
        Text("Lead",remove ? L("Removing program files","حذف فایل‌های برنامه") :
            percent < 10 ? L("Checking the installation folder","بررسی پوشهٔ نصب") :
            percent < 75 ? L("Unpacking and verifying files","استخراج و بررسی فایل‌ها") :
            percent < 94 ? L("Installing the application","نصب فایل‌های برنامه") :
            L("Finishing setup","تکمیل نصب"));
    }
    string Explain(string message)
    {
        if (!fa) return message;
        if (message.StartsWith("Choose a local folder")) return "مسیر کامل یک پوشه در درایو محلی را وارد کنید. طول مسیر نباید بیشتر از ۱۵۵ نویسه باشد.";
        if (message.StartsWith("Choose an empty folder")) return "یک پوشهٔ خالی انتخاب کنید. نسخهٔ پرتابل را جدا نگه دارید.";
        if (message.StartsWith("A different network")) return "سرویس شبکه متعلق به نصب دیگری است. ابتدا آن را از همان برنامه حذف کنید یا گزینهٔ نصب سرویس را خاموش کنید.";
        if (message.StartsWith("Network service")) return "عملیات سرویس شبکه کامل نشد. وضعیت سرویس را بررسی و دوباره تلاش کنید.";
        if (message.StartsWith("Administrator approval")) return "تأیید مدیر سیستم و پوشهٔ محافظت‌شدهٔ Program Files لازم است.";
        if (message.StartsWith("A different installation")) return "مسیر نصب یا میانبرها متعلق به برنامهٔ دیگری هستند.";
        if (message.StartsWith("All-users setup")) return "نصب برای همهٔ کاربران کامل نشد. نصاب‌های دیگر را ببندید و مسیر نصب را بررسی کنید.";
        if (message.StartsWith("Exit V2rayF") && machine) return "ابتدا در همهٔ نشست‌های ویندوز از منوی کنار ساعت برنامه را ببندید.";
        if (message.StartsWith("Exit V2rayF")) return "ابتدا از منوی کنار ساعت ویندوز، از برنامه خارج شوید.";
        if (message.StartsWith("At least 400")) return "برای نصب حداقل ۴۰۰ مگابایت فضای آزاد لازم است.";
        if (message.StartsWith("Disable Kill Switch")) return "Kill Switch را خاموش کنید، Stop را بزنید و سرویس شبکه را از تنظیمات حذف کنید. سپس از برنامه خارج شوید.";
        if (message.StartsWith("Linked locations")) return "پوشهٔ اصلی را انتخاب کنید. مسیرهای پیوندی پشتیبانی نمی‌شوند.";
        return message;
    }
    void Update()
    {
        host.Title = remove ? L("Uninstall V2rayF","حذف V2rayF") : L("V2rayF Setup","نصب V2rayF");
        Get<Grid>("Body").FlowDirection = fa ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        TextOptions.SetTextFormattingMode(Get<Grid>("Body"), TextFormattingMode.Ideal);
        Caption("Theme", light ? L("Dark theme","تم تیره") : L("Light theme","تم روشن"));
        Caption("Close", L("Close","بستن"));
        Caption("Minimize", L("Minimize","کوچک کردن"));
        Segment("English",!fa);
        Segment("Persian",fa);
        bool edit = !remove && !busy && !done && failure==null;
        Get<Grid>("Options").Visibility = Show(edit);
        Get<StackPanel>("Status").Visibility = Show(!edit);
        Get<Border>("Bar").Visibility = Show(busy && !machine);
        Get<TextBlock>("Percent").Visibility = Show(busy && !machine);
        Get<ProgressBar>("MachineProgress").Visibility = Show(busy && machine);
        Button("Close").IsEnabled = !busy;
        Button("Cancel").Content = L("Cancel","انصراف");
        Button("Cancel").Visibility = Show(!done && !busy);
        Button("Action").IsEnabled = !busy;
        Button("Action").Visibility = Show(!busy);
        Button("MinimizeProgress").Visibility = Show(busy);
        Button("MinimizeProgress").Content = L("Minimize","کوچک کردن");
        Button("Action").IsDefault = !remove || done || failure!=null;
        Button("Action").Background = remove && !done && failure==null ? new SolidColorBrush(Color.FromRgb(193,50,59)) : Ink("Action");
        Get<Shape>("Arrow").Visibility = Show(edit || (done && !remove && Check("Launch").IsChecked==true));
        Text("SystemInfo",L("Windows x64   ·   359 MB","ویندوز ۶۴ بیتی   ·   ۳۵۹ مگابایت"));
        Text("Kicker",remove ? L("Current user","حساب کاربری فعلی") : L("Offline setup","نصب آفلاین"));
        Text("Hint",remove ? L("Windows x64","ویندوز ۶۴ بیتی") :
            L(".NET 10 and all three cores included","دات‌نت ۱۰ و هر سه هسته همراه برنامه‌اند"));
        var status = Get<Shape>("StatusIcon");
        status.Stroke = Ink(done?"Success":remove || failure!=null?"Error":"Accent");
        status.Data = Geometry.Parse(done ? "M21.5,12 A9.5,9.5 0 1 1 2.5,12 A9.5,9.5 0 1 1 21.5,12 Z M7.5,12 L10.5,15 L16.5,9" :
            remove || failure!=null ? "M12,2.5 L22,20 H2 Z M12,9 V13 M12,16 V16.3" :
            "M12,3 V15 M7,10 L12,15 L17,10 M3,15 V19 Q3,21 5,21 H19 Q21,21 21,19 V15");
        Text("Destination",folder);
        Get<TextBlock>("Destination").TextAlignment = fa ? TextAlignment.Right : TextAlignment.Left;
        Get<TextBlock>("Destination").ToolTip = folder;
        Get<TextBlock>("Destination").Visibility = Show(!remove || !done);
        Get<TextBlock>("Details").ToolTip=null;
        if (machine && remove) Text("Kicker",L("All users","همهٔ کاربران"));
        if (failure != null) {
            Text("Title",remove?L("Uninstall V2rayF","حذف V2rayF"):L("V2rayF Setup","نصب V2rayF"));
            Text("Lead",L("Setup could not continue","ادامهٔ کار ممکن نیست"));
            Text("Details",Explain(failure));
            Get<TextBlock>("Destination").Visibility=Visibility.Collapsed;
            Text("ActionText",L("Back","بازگشت"));
            Get<TextBlock>("Details").ToolTip=failure;
        } else if (done) {
            Text("Title",remove ? L("V2rayF removed","برنامه حذف شد") : L("V2rayF is ready","برنامه آماده است"));
            Text("Lead",remove ? L("Uninstall complete","حذف کامل شد") : L("Installation complete","نصب کامل شد"));
            Text("Details",remove ? L("Your profiles, preferences and updated cores have been kept.",
                "پروفایل‌ها، تنظیمات و هسته‌های به‌روزشده حفظ شدند.") :
                L("Open V2rayF from Start and import your server profile. Xray, sing-box and Mihomo are ready to use.",
                  "برنامه را از منوی شروع باز کنید و پروفایل سرورتان را وارد کنید. هسته‌های Xray، sing-box و Mihomo آماده‌اند."));
            Text("ActionText",!remove && Check("Launch").IsChecked == true ? L("Open V2rayF","اجرای برنامه") : L("Finish","پایان"));
        } else if (busy) {
            Text("Title",remove ? L("Removing V2rayF","در حال حذف برنامه") :
                upgrade ? L("Updating V2rayF","به‌روزرسانی برنامه") : L("Installing V2rayF","در حال نصب برنامه"));
            ProgressView();
            if (machine) Text("Lead",remove ? L("Removing the shared installation","حذف نسخهٔ مشترک")
                : L("Installing for all users","نصب برای همهٔ کاربران"));
            Text("Details",remove ? L("Keeping your profiles and preferences.","پروفایل‌ها و تنظیمات شما حفظ می‌شوند.") :
                L("V2rayF, .NET 10, Xray, sing-box and Mihomo","برنامه، دات‌نت ۱۰ و هسته‌های اتصال"));
        } else if (remove) {
            Text("Title",L("Remove V2rayF?","برنامه حذف شود؟"));
            Text("Lead",L("Your profiles and settings will be kept","پروفایل‌ها و تنظیمات حفظ می‌شوند"));
            Text("Details",L("Setup will remove the app, its shortcuts and bundled cores. If you installed the network service, turn off Kill Switch, select Stop and remove the service in Settings. Then exit V2rayF from the tray.",
                "برنامه، میانبرها و هسته‌های اولیه حذف می‌شوند. اگر سرویس شبکه نصب است، Kill Switch را خاموش کنید، Stop را بزنید و سرویس را در تنظیمات حذف کنید. سپس از منوی کنار ساعت از برنامه خارج شوید."));
            if (machine) Text("Details",L("Exit V2rayF in every session first. Setup removes the shared app, its shortcuts and its network service. Each account keeps its own data.",
                "ابتدا برنامه را در همهٔ نشست‌ها ببندید. نسخهٔ مشترک، میانبرها و سرویس شبکهٔ آن حذف می‌شوند. داده‌های هر حساب حفظ می‌شوند."));
            Text("ActionText",L("Uninstall","حذف برنامه"));
        } else {
            Text("Title",upgrade ? L("Update V2rayF","به‌روزرسانی V2rayF") : L("Install V2rayF","نصب V2rayF"));
            Button("Personal").Content = L("Install for me only","نصب فقط برای من");
            Button("Everyone").Content = L("Install for all users","نصب برای همهٔ کاربران");
            Segment("Personal", !machine);
            Segment("Everyone", machine);
            Text("ServiceTitle",machine ? L("Install V2rayF Network Service","نصب سرویس شبکهٔ V2rayF")
                : L("Optional network service","سرویس شبکهٔ اختیاری"));
            Text("ServiceHint",!machine ? L("You can install it later when enabling TUN or Kill Switch.",
                "هنگام فعال‌سازی TUN یا Kill Switch می‌توانید سرویس را نصب کنید.")
                : !Check("Service").IsEnabled ? L("Already installed for all users. Setup will keep it.",
                "سرویس برای همهٔ کاربران نصب شده و حفظ می‌شود.")
                : L("Use TUN and Kill Switch without additional administrator prompts.",
                "استفاده از TUN و Kill Switch بدون تأیید دوبارهٔ مدیر سیستم"));
            System.Windows.Automation.AutomationProperties.SetName(Check("Service"),Get<TextBlock>("ServiceTitle").Text);
            Text("Location",L("Installation folder","پوشهٔ نصب"));
            System.Windows.Automation.AutomationProperties.SetName(Location,Get<TextBlock>("Location").Text);
            Location.HorizontalContentAlignment = fa ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            Button("Browse").Content = L("Browse…","انتخاب…");
            Check("Desktop").Content = L("Create a desktop shortcut","ایجاد میانبر روی دسکتاپ");
            Check("Launch").Content = L("Open V2rayF after installation","اجرای برنامه پس از نصب");
            if (upgrade) {
                Text("Kicker",L("Updates keep your profiles","پروفایل‌ها حفظ می‌شوند"));
                Text("Hint",L("Exit V2rayF from the tray first","ابتدا از منوی کنار ساعت خارج شوید"));
            }
            if (machine) {
                Text("Kicker",L("Administrator approval required","نیاز به تأیید مدیر سیستم"));
                Text("Hint", L("Each account keeps its own settings","تنظیمات هر حساب جداگانه ذخیره می‌شود"));
            }
            Text("ActionText",upgrade ? L("Update","به‌روزرسانی") : L("Install","نصب"));
        }
        System.Windows.Automation.AutomationProperties.SetName(Button("Action"),Get<TextBlock>("ActionText").Text);
    }

    [STAThread]
    static int Main(string[] args)
    {
        try {
#if REMOVE
            const bool remove = true;
            if (args.Length > 0 && args[0] == "/machine") return RunWorker(args,true);
            bool copied = args.Length == 1 && (args[0] == "/remove" || args[0] == "/remove-all");
            bool shared = copied ? args[0] == "/remove-all" :
                string.Equals(Path.GetDirectoryName(Installer.Bundle.Location),Installer.MachinePath,StringComparison.OrdinalIgnoreCase);
            var previous = shared ? Installer.MachineExisting : Installer.Existing;
            if (previous == null) throw new IOException("V2rayF is not registered for this installation.");
            if (!copied) {
                string copy = Path.Combine(Path.GetTempPath(),"V2rayF-Uninstall-"+Guid.NewGuid().ToString("N")+".exe");
                File.Copy(Installer.Bundle.Location,copy,false);
                Process.Start(new ProcessStartInfo(copy,shared ? "/remove-all" : "/remove"){ UseShellExecute=false, WorkingDirectory=Path.GetTempPath() });
                return 0;
            }
#else
            const bool remove = false;
            if (args.Length > 0 && args[0] == "/machine") return RunWorker(args,false);
            var previous = Installer.Existing ?? Installer.MachineExisting;
#endif
            using var gate = new Mutex(true,@"Local\V2rayF-Setup-Windows-x64",out var single);
            if (!single) throw new IOException("V2rayF Setup is already open.");
            var ui = new Wizard(remove,previous,CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa");
            return new Application().Run(ui.host);
        } catch (Exception ex) {
            MessageBox.Show(ex.Message, "V2rayF Setup", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }
}
