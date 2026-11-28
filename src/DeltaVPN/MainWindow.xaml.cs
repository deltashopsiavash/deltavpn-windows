using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace DeltaVPN;
public partial class MainWindow:Window {
    readonly Api api=new();readonly Engine engine=new();readonly DispatcherTimer tick=new(){Interval=TimeSpan.FromSeconds(1)};
    readonly CancellationTokenSource lifetime=new();readonly Forms.NotifyIcon tray;
    static readonly Mutex singleton;
    static readonly bool firstInstance;
    static MainWindow(){singleton=new Mutex(true,"Local\\DeltaVPN.Desktop",out bool created);firstInstance=created;}
    Account? account;string? token;Profile? selected,active;List<Row> rows=new();bool busy,polling,sampling,connected,english,closing;long connectedAt,lastPoll,lastVerified,lastCatalog;long revision,reconnect;int sequence;
    string purchase="deltavpn1bot",support="delta_vpn12";
    sealed class Row(Profile p,string ping="—"){public Profile Profile{get;}=p;public string Name=>Profile.Name;public string Ping{get;set;}=ping;}
    string T(string fa,string en)=>english?en:fa;
    public MainWindow(){
        InitializeComponent();if(!firstInstance){Loaded+=(_,_)=>Close(); }
        tray=new Forms.NotifyIcon{Icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)??System.Drawing.SystemIcons.Shield,Text="Delta VPN",Visible=firstInstance};
        var menu=new Forms.ContextMenuStrip();menu.Items.Add("Open",null,(_,_)=>Dispatcher.Invoke(ShowWindow));menu.Items.Add("Connect / Disconnect",null,(_,_)=>Dispatcher.Invoke(async()=>await Toggle()));menu.Items.Add("Exit",null,(_,_)=>Dispatcher.Invoke(()=>{closing=true;Close();}));tray.ContextMenuStrip=menu;tray.DoubleClick+=(_,_)=>Dispatcher.Invoke(ShowWindow);
        StateChanged+=(_,_)=>{if(WindowState==WindowState.Minimized)Hide();};IsVisibleChanged+=(_,_)=>{if(IsVisible)Power.Resume();else Power.Pause();};
        Loaded+=async(_,_)=>{if(!firstInstance)return;tick.Tick+=Tick;tick.Start();await Contacts();token=SessionStore.Read();if(token!=null)await Restore();};
        Render();
    }
    void ShowWindow(){Show();WindowState=WindowState.Normal;Activate();}
    async Task Contacts(){try{var j=await api.Call(new{action="public_config"},lifetime.Token);foreach(var k in new[]{"purchase","support"})if(j.TryGetProperty(k,out var p)&&Regex.IsMatch(p.GetString()??"","^[A-Za-z][A-Za-z0-9_]{4,31}$")){if(k=="purchase")purchase=p.GetString()!;else support=p.GetString()!;}}catch{}}
    void Say(string text){StateText.Text=text;LoginStatus.Text=text;}
    void Apply(Account a,bool catalog){
        account=a;token=a.Token;lastVerified=Environment.TickCount64;
        if(catalog&&a.Ready){
            var profiles=a.Configs.Select(Profiles.Parse).Where(p=>p!=null).Cast<Profile>().ToList();
            if(!a.CanConnect||profiles.Count>0||a.Configs.Length>0){
                string? old=selected?.Raw;string? oldName=selected?.Name;rows=profiles.Select(p=>new Row(p,rows.FirstOrDefault(r=>r.Profile.Raw==p.Raw)?.Ping??"—")).ToList();
                selected=profiles.FirstOrDefault(p=>p.Raw==old)??profiles.FirstOrDefault(p=>p.Name==oldName)??profiles.FirstOrDefault();
                revision=a.Revision;reconnect=a.Reconnect;lastCatalog=Environment.TickCount64;Filter();
                var counts=string.Join(" · ",a.Configs.GroupBy(XrayProfiles.Kind).Select(g=>g.Key+": "+g.Count()));
                ServerNote.Text=profiles.Count+" / "+a.Configs.Length+" "+T("سرور قابل استفاده","supported servers")+(a.Configs.Length>profiles.Count?"\n"+counts+"\n"+T("بعضی فرمت‌ها پشتیبانی نمی‌شوند.","Some formats are unsupported."):"");
            }else if(a.CanConnect)ServerNote.Text=T("دریافت سرورها موقتاً ناموفق است.","Server catalog temporarily unavailable.");
        }else if(catalog&&!a.Ready){ServerNote.Text=T("سرور ربات هنوز کانفیگ‌ها را تحویل نداده؛ دوباره تلاش می‌شود.","API catalog unavailable; retrying.");
        }
        if(!a.CanConnect&&connected)Stop();Render();
    }
    async Task Restore(){
        if(busy||token==null)return;busy=true;Render();Say(T("در حال ورود خودکار…","Restoring session…"));
        try{Apply(await api.Session(token,lifetime.Token),true);Say(T("به دلتا خوش آمدید","Welcome to Delta"));}
        catch(ApiException e)when(e.Revoked){Reset();}
        catch{Say(T("دریافت حساب موقتاً ناموفق است؛ ورود ذخیره شده و دوباره تلاش می‌شود.","Temporary account error; saved session retained. Retrying."));}
        finally{busy=false;Render();}
    }
    async void Login_Click(object sender,RoutedEventArgs e){
        if(busy)return;if(token!=null&&string.IsNullOrWhiteSpace(UserInput.Text)&&PasswordInput.Password==""){await Restore();return;}
        if(string.IsNullOrWhiteSpace(UserInput.Text)||PasswordInput.Password==""){Say(T("نام کاربری و رمز را وارد کنید.","Enter username and password."));return;}
        busy=true;Render();var password=PasswordInput.Password;PasswordInput.Clear();
        try{var a=await api.Login(UserInput.Text.Trim(),password,lifetime.Token);SessionStore.Save(a.Token);Apply(a,true);UserInput.Clear();Say(T("ورود موفق","Signed in"));}
        catch(ApiException ex){Say(ex.Reason=="device_limit"?T("ظرفیت دستگاه‌ها تکمیل است؛ از ربات دستگاه قدیمی را حذف کنید.","Device limit reached; remove an old device in the bot."):T("ورود ناموفق؛ اطلاعات یا وضعیت اشتراک را بررسی کنید.","Sign-in failed; check credentials and subscription."));}
        catch{Say(T("ارتباط با سرور ناموفق بود.","Server connection failed."));}finally{busy=false;Render();}
    }
    async void Tick(object? sender,EventArgs e){
        if(closing)return;var now=Environment.TickCount64;
        if(connected&&(!engine.Running||account?.CanConnect!=true||now-lastVerified>120000)){Stop();Say(T("اتصال متوقف شد؛ اعتبار یا پاسخ سرور بررسی شود.","Connection stopped; verify subscription or server response."));}
        if(connected){TimerText.Text=FormatTime((now-connectedAt)/1000);if(!sampling){sampling=true;var generation=sequence;try{var speed=await engine.Traffic(lifetime.Token);if(generation==sequence&&connected){DownText.Text="↓  "+Rate(speed.Down);UpText.Text="↑  "+Rate(speed.Up);}}catch{}finally{sampling=false;}}}
        UpdateQuota();
        if(now-lastPoll>=30000&&!busy&&!polling){lastPoll=now;if(account==null&&token!=null){await Restore();return;}if(account!=null)await Poll();}
    }
    async Task Poll(){
        if(token==null||polling)return;polling=true;var generation=sequence;string current=token;
        try{
            var a=await api.Status(current,lifetime.Token);if(generation!=sequence||token!=current||busy)return;
            bool refresh=a.CanConnect&&(a.Revision>revision||rows.Count==0||Environment.TickCount64-lastCatalog>=a.Minutes*60000L);
            long oldReconnect=reconnect;Apply(a,false);
            if(refresh){
                var fresh=await api.Session(current,lifetime.Token);if(generation!=sequence||token!=current||busy)return;
                Apply(fresh,true);
                if(connected&&fresh.Ready&&fresh.Reconnect>oldReconnect){
                    // Only an explicit administrative reconnect revision restarts the active tunnel.
                    var target=rows.FirstOrDefault(r=>r.Profile.Name==active?.Name)?.Profile??selected;
                    if(target!=null){Stop();await Connect(target);}
                }
            }
        }catch(ApiException e)when(e.Revoked){if(token==current)Reset();}
        catch{/* transient API errors retain credentials; a connected session has a bounded freshness deadline */}
        finally{polling=false;}
    }
    async Task Toggle(){if(connected){Stop();Say(T("اتصال قطع شد","Disconnected"));return;}if(busy)return;await Connect(selected);}
    async Task Connect(Profile? preferred){
        if(busy||token==null)return;busy=true;sequence++;Render();Say(T("در حال بررسی اشتراک و اتصال…","Verifying subscription and connecting…"));
        try{
            var fresh=await api.Session(token,lifetime.Token);Apply(fresh,true);
            if(!fresh.CanConnect||!fresh.Ready)throw new InvalidOperationException();
            var p=rows.FirstOrDefault(r=>r.Profile.Raw==preferred?.Raw)?.Profile??rows.FirstOrDefault(r=>r.Profile.Name==preferred?.Name)?.Profile??selected;
            if(p==null)throw new InvalidOperationException();
            selected=p;await engine.Start(p,true,lifetime.Token);
            if(await engine.Ping(lifetime.Token)<=0)throw new InvalidOperationException("Tunnel health check failed");
            connected=true;active=p;connectedAt=Environment.TickCount64;Say(T("اتصال برقرار است","Connected"));
        }catch(ApiException ex)when(ex.Revoked){Reset();}
        catch{Stop();Say(T("اتصال ناموفق بود؛ کانفیگ، دسترسی شبکه یا موتور را بررسی کنید.","Connection failed; check profile, network or engine."));}
        finally{busy=false;Render();}
    }
    void Stop(){sequence++;engine.Stop();connected=false;active=null;connectedAt=0;DownText.Text="↓  0 B/s";UpText.Text="↑  0 B/s";Render();}
    void Reset(){Stop();SessionStore.Clear();token=null;account=null;rows.Clear();selected=null;Filter();Say(T("نشست پایان یافته؛ دوباره وارد شوید.","Session ended; sign in again."));Render();}
    async void Power_Click(object sender,RoutedEventArgs e)=>await Toggle();
    async void Ping_Click(object sender,RoutedEventArgs e)=>await Test(false);
    async void Quick_Click(object sender,RoutedEventArgs e)=>await Test(true);
    async Task Test(bool quick){
        if(busy||token==null||quick&&connected)return;busy=true;sequence++;Render();Say(T("در حال تست واقعی پینگ…","Testing real latency…"));Profile? best=null;int bestTime=int.MaxValue;
        try{
            if(connected){int ms=await engine.Ping(lifetime.Token);var r=rows.FirstOrDefault(x=>x.Profile.Raw==active?.Raw);if(r!=null)r.Ping=ms>0?ms+" ms":T("ناموفق","Failed");Say(ms>0?ms+" ms":T("پینگ ناموفق","Ping failed"));}
            else{
                var a=await api.Session(token,lifetime.Token);Apply(a,true);if(!a.CanConnect||!a.Ready)throw new InvalidOperationException();
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);deadline.CancelAfter(TimeSpan.FromMinutes(2));
                foreach(var r in rows.ToArray()){
                    if(deadline.IsCancellationRequested)break;int ms=-1;
                    using var probe=new Engine();try{await probe.Start(r.Profile,false,deadline.Token);ms=await probe.Ping(deadline.Token);}catch{}
                    r.Ping=ms>0?ms+" ms":T("ناموفق","Failed");ServerList.Items.Refresh();
                    if(ms>0&&ms<bestTime){bestTime=ms;best=r.Profile;}
                }Say(best==null?T("هیچ سروری پاسخ نداد.","No server responded."):T("تست پینگ پایان یافت.","Latency test complete."));
            }
        }catch(ApiException ex)when(ex.Revoked){Reset();}catch{Say(T("تست ناموفق بود.","Test failed."));}finally{busy=false;ServerList.Items.Refresh();Render();}
        if(quick&&best!=null)await Connect(best);
    }
    void Filter(){if(ServerList==null||SearchInput==null)return;var found=rows.Where(r=>r.Name.Contains(SearchInput.Text,StringComparison.CurrentCultureIgnoreCase)).ToList();ServerList.ItemsSource=found;ServerList.SelectedItem=found.FirstOrDefault(r=>r.Profile.Raw==selected?.Raw);}
    void Search_Changed(object sender,TextChangedEventArgs e)=>Filter();
    void Server_Changed(object sender,SelectionChangedEventArgs e){if(!connected&&ServerList.SelectedItem is Row r)selected=r.Profile;}
    void UpdateQuota(){if(account==null)return;var a=account;double percent=Math.Clamp(100.0*a.Remaining/a.Limit,0,100);QuotaText.Text=percent.ToString("0")+"%";QuotaBar.Value=percent;QuotaArc.StrokeDashArray=new System.Windows.Media.DoubleCollection{Math.Max(.01,percent*0.3186),Math.Max(.01,(100-percent)*0.3186)};NameText.Text=a.Name;VolumeText.Text=T("باقی‌مانده: ","Remaining: ")+(a.Remaining/1073741824.0).ToString("0.###")+" / "+(a.Limit/1073741824.0).ToString("0.###")+" GB";ExpiryText.Text=T("اعتبار: ","Validity: ")+TimeSpan.FromSeconds(a.Seconds).Days+T(" روز"," days")+" "+TimeSpan.FromSeconds(a.Seconds).Hours+"h";}
    static string FormatTime(long s)=>string.Format("{0:00}:{1:00}:{2:00}",s/3600,s/60%60,s%60);
    static string Rate(long b)=>b>=1048576?(b/1048576.0).ToString("0.00")+" MB/s":b>=1024?(b/1024.0).ToString("0.0")+" KB/s":Math.Max(0,b)+" B/s";
    void Render(){if(!IsInitialized)return;LoginPage.Visibility=account==null?Visibility.Visible:Visibility.Collapsed;Dashboard.Visibility=account==null?Visibility.Collapsed:Visibility.Visible;Power.State(connected,busy);Power.IsEnabled=connected||!busy&&account?.CanConnect==true&&rows.Count>0;TimerPanel.Visibility=connected?Visibility.Visible:Visibility.Collapsed;PingButton.IsEnabled=!busy&&account?.CanConnect==true&&rows.Count>0;QuickButton.IsEnabled=!busy&&!connected&&account?.CanConnect==true&&rows.Count>0;ServerList.IsEnabled=!busy&&!connected;LoginButton.IsEnabled=!busy;LogoutNav.IsEnabled=!busy;UpdateQuota();tray.Text=connected?"Delta VPN • Connected":"Delta VPN";}
    void Home_Click(object sender,RoutedEventArgs e)=>Power.Focus();
    void Servers_Click(object sender,RoutedEventArgs e)=>SearchInput.Focus();
    void Account_Click(object sender,RoutedEventArgs e){if(account!=null)MessageBox.Show(NameText.Text+"\n"+VolumeText.Text+"\n"+ExpiryText.Text,"Delta VPN");}
    async void Devices_Click(object sender,RoutedEventArgs e){
        if(token==null||busy)return;try{var j=await api.Call(new{action="devices",token},lifetime.Token);long current=j.GetProperty("current_id").GetInt64();var w=new Window{Title=T("دستگاه‌های من","My devices"),Owner=this,Width=480,Height=440,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=System.Windows.Media.Brushes.DarkSlateGray};var stack=new StackPanel{Margin=new Thickness(18)};w.Content=new ScrollViewer{Content=stack};stack.Children.Add(new TextBlock{Text=T("ظرفیت دستگاه: ","Device limit: ")+j.GetProperty("device_limit").GetInt32(),FontSize=18,Margin=new Thickness(0,0,0,12)});
            foreach(var item in j.GetProperty("devices").EnumerateArray()){long id=item.GetProperty("id").GetInt64();var model=item.GetProperty("model").GetString();var button=new Button{Content=model+(id==current?T(" (این دستگاه)"," (This device)"):T(" — خروج"," — Remove")),IsEnabled=id!=current};button.Click+=async(_,_)=>{if(MessageBox.Show(T("این دستگاه خارج شود؟","Remove this device?"),"Delta VPN",MessageBoxButton.YesNo)==MessageBoxResult.Yes){try{await api.Call(new{action="revoke_device",token,device=id},lifetime.Token);button.IsEnabled=false;}catch{MessageBox.Show(T("عملیات ناموفق","Operation failed"));}}};stack.Children.Add(button);}w.ShowDialog();
        }catch{Say(T("دریافت دستگاه‌ها ناموفق بود.","Could not load devices."));}}
    async void News_Click(object sender,RoutedEventArgs e){if(token==null)return;try{var j=await api.Call(new{action="news",token},lifetime.Token);var text=string.Join("\n\n────────\n\n",j.GetProperty("news").EnumerateArray().Select(n=>n.GetProperty("body").GetString()));MessageBox.Show(string.IsNullOrEmpty(text)?T("اعلانی وجود ندارد.","No announcements."):text,"Delta VPN");}catch{Say(T("دریافت اعلان ناموفق بود.","Could not load announcements."));}}
    static void Open(string url){try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch{}}
    void Buy_Click(object sender,RoutedEventArgs e)=>Open("https://t.me/"+purchase);
    void Support_Click(object sender,RoutedEventArgs e)=>Open("https://t.me/"+support);
    void Update_Click(object sender,RoutedEventArgs e)=>Open("https://github.com/deltashopsiavash/deltavpn-windows/releases");
    async void Logout_Click(object sender,RoutedEventArgs e){if(busy||token==null)return;var old=token;Stop();busy=true;try{await api.Call(new{action="logout",token=old},lifetime.Token);Reset();}catch{Say(T("خروج از سرور ناموفق بود؛ دوباره تلاش کنید.","Server logout failed; retry."));}finally{busy=false;Render();}}
    void Language_Click(object sender,RoutedEventArgs e){
        english=!english;LoginCaption.Text=T("ورود به حساب دلتا","Sign in to Delta");UserLabel.Text=T("نام کاربری","Username");PassLabel.Text=T("رمز عبور","Password");LoginButton.Content=T("ورود به حساب","Sign in");LoginSupport.Content=SupportNav.Content=T("پشتیبانی","Support");LoginBuy.Content=BuyNav.Content=T("خرید اشتراک","Buy subscription");HomeNav.Content=T("صفحه اصلی","Home");ServersNav.Content=T("سرورها","Servers");DevicesNav.Content=T("دستگاه‌های من","My devices");AccountNav.Content=AccountHeader.Text=T("حساب و اشتراک","Account & subscription");NewsNav.Content=T("اعلان‌ها","News");UpdateNav.Content=T("به‌روزرسانی برنامه","App updates");LogoutNav.Content=T("خروج از حساب","Sign out");ServersHeader.Text=T("سرورهای قابل اتصال","Available servers");TimerLabel.Text=T("مدت اتصال","Connection duration");PingButton.Content=T("تست پینگ","Ping test");QuickButton.Content=T("⚡ اتصال سریع","⚡ Quick connect");Say(connected?T("اتصال برقرار است","Connected"):T("برای اتصال لمس کنید","Tap to connect"));Render();
    }
    protected override void OnClosing(CancelEventArgs e){if(!closing&&connected){e.Cancel=true;Hide();return;}closing=true;tick.Stop();lifetime.Cancel();engine.Dispose();tray.Visible=false;tray.Dispose();base.OnClosing(e);}
}