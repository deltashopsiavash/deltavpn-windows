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
    string updateVersion="",updateUrl="";
    bool updateChecking;
    long lastUpdateCheck;
    static Version InstalledVersion=>typeof(MainWindow).Assembly.GetName().Version??new Version(0,0,0);
    void DecodeUpdate(JsonElement j){
        updateVersion="";updateUrl="";
        if(!j.TryGetProperty("windows_update",out var u)||u.ValueKind!=JsonValueKind.Object||
           !u.TryGetProperty("enabled",out var enabled)||enabled.ValueKind!=JsonValueKind.True||
           !u.TryGetProperty("version",out var v)||v.ValueKind!=JsonValueKind.String||
           !u.TryGetProperty("url",out var link)||link.ValueKind!=JsonValueKind.String)return;
        string version=v.GetString()??"",url=link.GetString()??"";
        if(!Regex.IsMatch(version,@"^(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})$")||
           !Version.TryParse(version,out var candidate)||candidate<=new Version(InstalledVersion.Major,InstalledVersion.Minor,InstalledVersion.Build)||
           url!="https://github.com/deltacoms/deltavpn/releases/download/windows-v"+version+"/DeltaVPN-Setup-"+version+"-x64.exe")return;
        updateVersion=version;updateUrl=url;
    }
    void RenderUpdate(){
        UpdateNav.Visibility=updateUrl.Length>0?Visibility.Visible:Visibility.Collapsed;
        UpdateNav.Content=T("به‌روزرسانی برنامه","App update")+" "+updateVersion;
        UpdateNav.IsEnabled=!updateChecking;
        UpdateNav.Foreground=new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(53,232,160));
    }
    bool guardActive,guardKnown,guardBusy,connectFailed;long lastGuardCheck;
    CancellationTokenSource? connectAttempt;
    readonly Queue<(long Down,long Up)> rateSamples=new();
    void ShowRate(long down,long up){
        rateSamples.Enqueue((Math.Max(0,down),Math.Max(0,up)));
        while(rateSamples.Count>3)rateSamples.Dequeue();
        DownText.Text=Rate((long)rateSamples.Average(x=>(double)x.Down));
        UpText.Text=Rate((long)rateSamples.Average(x=>(double)x.Up));
    }
    async Task RefreshGuard(){
        if(guardBusy||closing)return;guardBusy=true;
        try{int status=await NetworkGuard.Run("status");guardKnown=status is 0 or 1;guardActive=status==0;}
        catch{guardKnown=false;}finally{guardBusy=false;if(!closing)Render();}
    }
    async Task SecurityToggle(){
        if(guardBusy||busy)return;
        guardBusy=true;
        try{
            int status=await NetworkGuard.Run("status");
            if(status==1&&!connected){Say(T("ابتدا به دلتا متصل شوید، سپس کیل سوئیچ را فعال کنید.","Connect to Delta before enabling Kill Switch."));return;}
            if(status==1&&MessageBox.Show(T("پس از قطع VPN اینترنت مسدود می‌ماند؛ برای آزادسازی، کیل سوئیچ را خاموش کنید. فعال شود؟","Internet stays blocked after VPN disconnects. Disable Kill Switch to restore access. Enable?"),"Delta VPN",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            int result=await NetworkGuard.Run(status==1?"on":"off");
            int confirmed=await NetworkGuard.Run("status");
            guardKnown=confirmed is 0 or 1;guardActive=confirmed==0;
            if(result!=0||!guardKnown||guardActive!=(status==1))Say(T("تغییر کیل سوئیچ تأیید نشد؛ دوباره بررسی کنید.","Kill Switch change not confirmed; check again."));
            else Say(guardActive?T("کیل سوئیچ فعال شد","Kill Switch enabled"):T("کیل سوئیچ خاموش شد","Kill Switch disabled"));
        }catch{guardKnown=false;Say(T("خطای فیلتر شبکه ویندوز","Windows network filter error"));}
        finally{guardBusy=false;Render();}
    }
    async void Security_Click(object sender,RoutedEventArgs e)=>await SecurityToggle();
    void Min_Click(object sender,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    void Max_Click(object sender,RoutedEventArgs e)=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
    void Close_Click(object sender,RoutedEventArgs e)=>Close();
    sealed class Row(Profile p,string ping="—"){
        public Profile Profile{get;}=p;public string Name=>Profile.Name;public string Ping{get;set;}=ping;
        public int Latency{get;set;}=int.TryParse(ping.Replace(" ms",""),out int value)?value:-1;
        public string Country=>CountryCode(Name);
        public bool IsActive{get;set;}
        static string CountryCode(string name){
            if(Regex.IsMatch(name,@"آلمان|Germany|Deutschland|🇩🇪|\bDE\b",RegexOptions.IgnoreCase))return "DE";
            if(Regex.IsMatch(name,@"هلند|Netherlands|Holland|🇳🇱|\bNL\b",RegexOptions.IgnoreCase))return "NL";
            if(Regex.IsMatch(name,@"فنلاند|Finland|🇫🇮|\bFI\b",RegexOptions.IgnoreCase))return "FI";
            if(Regex.IsMatch(name,@"فرانسه|France|🇫🇷|\bFR\b",RegexOptions.IgnoreCase))return "FR";
            if(Regex.IsMatch(name,@"انگلیس|بریتانیا|United Kingdom|🇬🇧|\bUK\b",RegexOptions.IgnoreCase))return "GB";
            if(Regex.IsMatch(name,@"آمریکا|United States|🇺🇸|\bUS\b",RegexOptions.IgnoreCase))return "US";
            return "";
        }
    }
    string T(string fa,string en)=>english?en:fa;
    public MainWindow(){
        InitializeComponent();VersionText.Text="v"+InstalledVersion.ToString(3);if(!firstInstance){Loaded+=(_,_)=>Close(); }
        tray=new Forms.NotifyIcon{Icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)??System.Drawing.SystemIcons.Shield,Text="Delta VPN",Visible=firstInstance};
        var menu=new Forms.ContextMenuStrip();menu.Items.Add("Open",null,(_,_)=>Dispatcher.Invoke(ShowWindow));menu.Items.Add("Connect / Disconnect",null,(_,_)=>Dispatcher.Invoke(async()=>await Toggle()));menu.Items.Add("Exit",null,(_,_)=>Dispatcher.Invoke(()=>{closing=true;Close();}));tray.ContextMenuStrip=menu;tray.DoubleClick+=(_,_)=>Dispatcher.Invoke(ShowWindow);
        StateChanged+=(_,_)=>{if(WindowState==WindowState.Minimized)Hide();};IsVisibleChanged+=(_,_)=>{if(IsVisible)Power.Resume();else Power.Pause();};
        Loaded+=async(_,_)=>{if(!firstInstance)return;tick.Tick+=Tick;tick.Start();await RefreshGuard();await Contacts();token=SessionStore.Read();if(token!=null)await Restore();};
        Render();
    }
    void ShowWindow(){Show();WindowState=WindowState.Normal;Activate();}
    async Task Contacts(){
        if(updateChecking||closing)return;
        updateChecking=true;lastUpdateCheck=Environment.TickCount64;
        try{
            var j=await api.Call(new{action="public_config"},lifetime.Token);
            DecodeUpdate(j);
            foreach(var k in new[]{"purchase","support"})
                if(j.TryGetProperty(k,out var p)&&p.ValueKind==JsonValueKind.String&&Regex.IsMatch(p.GetString()??"","^[A-Za-z][A-Za-z0-9_]{4,31}$")){
                    if(k=="purchase")purchase=p.GetString()!;else support=p.GetString()!;
                }
        }catch{updateVersion="";updateUrl="";}
        finally{updateChecking=false;if(!closing)RenderUpdate();}
    }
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
        if(closing)return;var now=Environment.TickCount64;if(now-lastGuardCheck>=10000&&!busy){lastGuardCheck=now;_ = RefreshGuard();}
        if(connected&&(!engine.Running||!Engine.TunnelPresent()||account?.CanConnect!=true||now-lastVerified>120000)){Stop();Say(T("اتصال متوقف شد؛ اعتبار یا پاسخ سرور بررسی شود.","Connection stopped; verify subscription or server response."));}
        if(connected){TimerText.Text=FormatTime((now-connectedAt)/1000);if(!sampling){sampling=true;var generation=sequence;try{var speed=await engine.Traffic(lifetime.Token);if(generation==sequence&&connected){ShowRate(speed.Down,speed.Up);}}catch{}finally{sampling=false;}}}
        UpdateQuota();
        if(now-lastUpdateCheck>=30000&&!updateChecking&&!busy)_ = Contacts();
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
    async Task Toggle(){if(connectAttempt!=null){connectAttempt.Cancel();return;}if(connected){Stop();Say(T("اتصال قطع شد","Disconnected"));return;}if(busy||guardBusy)return;await Connect(selected);}
    async Task Connect(Profile? preferred){
        if(busy||guardBusy||token==null)return;busy=true;connectFailed=false;sequence++;
        using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        request.CancelAfter(TimeSpan.FromSeconds(210));connectAttempt=request;Render();
        string stage="ACCOUNT";
        try{System.IO.File.Delete(System.IO.Path.Combine(SessionStore.Root,"connection-diagnostic.txt"));}catch{}
        Say(T("در حال بررسی اشتراک و اتصال…","Verifying subscription and connecting…"));
        try{
            var fresh=await api.Session(token,request.Token);Apply(fresh,true);
            if(!fresh.CanConnect||!fresh.Ready)throw new InvalidOperationException("ACCOUNT_OR_CATALOG");
            var p=rows.FirstOrDefault(r=>r.Profile.Raw==preferred?.Raw)?.Profile??rows.FirstOrDefault(r=>r.Profile.Name==preferred?.Name)?.Profile??selected;
            if(p==null)throw new InvalidOperationException("NO_PROFILE");
            selected=p;
            string failureCode="SERVER_UNREACHABLE";int ping=-1;Profile? working=null;
            var trace=new System.Collections.Generic.List<string>();
            foreach(var candidate in Profiles.Alternatives(p)){
                request.Token.ThrowIfCancellationRequested();
                try{
                    stage="BOOTSTRAP_DNS";
                    var bootstrap=await Engine.Bootstrap(candidate,request.Token);
                    stage="UPLINK";var uplink=Engine.FindUplink(candidate,bootstrap);
                    stage="PROXY_PREFLIGHT";
                    Say(T("در حال بررسی ارتباط واقعی با سرور…","Checking real server connectivity…"));
                    await engine.Start(candidate,false,request.Token,bootstrap:bootstrap,uplink:uplink);
                    ping=await engine.Ping(request.Token);
                    if(ping<=0)throw new InvalidOperationException(engine.Failure is {Length:>0} why?why:"SERVER_UNREACHABLE");
                    engine.Stop();
                    foreach(var stack in new[]{"mixed","system"}){
                        request.Token.ThrowIfCancellationRequested();
                        try{
                            stage="TUN_START";
                            Say(T("سرور پاسخ داد؛ در حال راه‌اندازی تونل ویندوز…","Server responded; starting Windows tunnel…"));
                            await engine.Start(candidate,true,request.Token,stack,bootstrap,uplink);
                            stage="GUARD";
                            int guard=await NetworkGuard.Run("status",request.Token);
                            if(guard==0){if(await NetworkGuard.Run("on",request.Token)!=0||await NetworkGuard.Run("status",request.Token)!=0)throw new InvalidOperationException("GUARD_REBIND");}
                            else if(guard!=1)throw new InvalidOperationException("GUARD_STATUS");
                            guardKnown=true;guardActive=guard==0;
                            stage="TUN_VERIFY";
                            Say(T("در حال بررسی عبور اینترنت از تونل…","Verifying internet through the tunnel…"));
                            if(await engine.Ping(request.Token)<=0)throw new InvalidOperationException(engine.Failure is {Length:>0} reason?"POST_TUN_"+reason:"PROXY_AFTER_TUN");
                            if(await engine.VerifyTunnel(request.Token)<=0)throw new InvalidOperationException("TUN_TRAFFIC_FAILED");
                            stage="WEB_VERIFY";
                            var webError=await engine.VerifyWeb(request.Token);
                            if(webError!=null)throw new InvalidOperationException(webError);
                            if(!engine.Running||!Engine.TunnelPresent())throw new InvalidOperationException("TUN_NOT_READY");
                            working=candidate;break;
                        }catch(Exception ex)when(!request.IsCancellationRequested){
                            failureCode=SafeCode(ex,stage);trace.Add((candidate.Xray==null?"sing-box":"Xray")+" / "+stack+" / "+stage+" / "+failureCode);WriteDiagnostic(string.Join("\n",trace));engine.Stop();
                        }
                    }
                    if(working!=null)break;
                }catch(Exception ex)when(!request.IsCancellationRequested){
                    failureCode=SafeCode(ex,stage);trace.Add((candidate.Xray==null?"sing-box":"Xray")+" / preflight / "+stage+" / "+failureCode);WriteDiagnostic(string.Join("\n",trace));engine.Stop();
                }
            }
            request.Token.ThrowIfCancellationRequested();
            if(working==null)throw new InvalidOperationException(failureCode);
            if(account?.CanConnect!=true)throw new InvalidOperationException("ACCOUNT_EXPIRED");
            connected=true;active=p;connectedAt=Environment.TickCount64;
            var row=rows.FirstOrDefault(r=>r.Profile.Raw==p.Raw);if(row!=null){row.Ping=ping+" ms";row.Latency=ping;}
            ServerList.Items.Refresh();
            Say(Engine.ExistingSystemProxy()?T("متصل؛ پروکسی دیگری در تنظیمات ویندوز فعال است. آن را بررسی کنید.","Connected; another system proxy is configured. Check Windows proxy settings."):T("متصل شد؛ دسترسی وب تأیید شد","Connected; web access verified"));
        }catch(ApiException ex)when(ex.Revoked){Reset();}
        catch(OperationCanceledException){Stop();Say(T("درخواست اتصال لغو شد یا مهلت آن پایان یافت","Connection cancelled or timed out"));}
        catch(Exception ex){Stop();connectFailed=true;string code=SafeCode(ex,stage);Say(T("اتصال ناموفق: ","Connection failed: ")+code);if(!System.IO.File.Exists(System.IO.Path.Combine(SessionStore.Root,"connection-diagnostic.txt")))WriteDiagnostic(code);}
        finally{connectAttempt=null;busy=false;if(!closing){Render();await RefreshGuard();}}
    }
    static string SafeCode(Exception ex,string stage){
        string code=ex is InvalidOperationException or TimeoutException?ex.Message:"";
        return Regex.IsMatch(code,"^[A-Z_]{3,40}$")?code:stage;
    }
    static void WriteDiagnostic(string code){
        try{System.IO.Directory.CreateDirectory(SessionStore.Root);System.IO.File.WriteAllText(System.IO.Path.Combine(SessionStore.Root,"connection-diagnostic.txt"),DateTimeOffset.Now.ToString("O")+" | "+code);}catch{}
    }
    void Stop(){sequence++;engine.Stop();connectFailed=false;connected=false;active=null;connectedAt=0;rateSamples.Clear();DownText.Text="0 B/s";UpText.Text="0 B/s";Render();}
    void Reset(){Stop();SessionStore.Clear();token=null;account=null;rows.Clear();selected=null;Filter();Say(T("نشست پایان یافته؛ دوباره وارد شوید.","Session ended; sign in again."));Render();}
    async void Power_Click(object sender,RoutedEventArgs e)=>await Toggle();
    async void Ping_Click(object sender,RoutedEventArgs e)=>await Test(false);
    async void Quick_Click(object sender,RoutedEventArgs e)=>await Test(true);
    async Task Test(bool quick){
        if(busy||token==null||quick&&connected)return;busy=true;sequence++;Render();Say(T("در حال تست واقعی پینگ…","Testing real latency…"));Profile? best=null;int bestTime=int.MaxValue;
        try{
            if(connected){int ms=await engine.Ping(lifetime.Token);var r=rows.FirstOrDefault(x=>x.Profile.Raw==active?.Raw);if(r!=null){r.Ping=ms>0?ms+" ms":T("ناموفق","Failed");r.Latency=ms;}Say(ms>0?ms+" ms":T("پینگ ناموفق","Ping failed"));}
            else{
                var a=await api.Session(token,lifetime.Token);Apply(a,true);if(!a.CanConnect||!a.Ready)throw new InvalidOperationException();
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);deadline.CancelAfter(TimeSpan.FromMinutes(2));
                foreach(var r in rows.ToArray()){
                    if(deadline.IsCancellationRequested)break;int ms=-1;
                    foreach(var candidate in Profiles.Alternatives(r.Profile)){
                        using var probe=new Engine();try{var bootstrap=await Engine.Bootstrap(candidate,deadline.Token);await probe.Start(candidate,false,deadline.Token,bootstrap:bootstrap,uplink:Engine.FindUplink(candidate,bootstrap));ms=await probe.Ping(deadline.Token);if(ms>0)break;}catch{if(deadline.IsCancellationRequested)break;}
                    }
                    r.Ping=ms>0?ms+" ms":T("ناموفق","Failed");r.Latency=ms;ServerList.Items.Refresh();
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
    void Render(){if(!IsInitialized)return;RenderUpdate();LoginPage.Visibility=account==null?Visibility.Visible:Visibility.Collapsed;Dashboard.Visibility=account==null?Visibility.Collapsed:Visibility.Visible;Power.State(connected,busy,connectFailed);Power.IsEnabled=connectAttempt!=null||connected||!busy&&!guardBusy&&account?.CanConnect==true&&rows.Count>0;TimerPanel.Visibility=connected?Visibility.Visible:Visibility.Collapsed;PingButton.IsEnabled=!busy&&account?.CanConnect==true&&rows.Count>0;QuickButton.IsEnabled=!busy&&!connected&&account?.CanConnect==true&&rows.Count>0;ServerList.IsEnabled=!busy&&!connected;LoginButton.IsEnabled=!busy;LogoutNav.IsEnabled=!busy;UpdateQuota();foreach(var r in rows)r.IsActive=connected&&r.Profile.Raw==active?.Raw;ServerList.Items.Refresh();SecurityNav.Content=guardKnown?(guardActive?T("کیل سوئیچ: فعال","Kill Switch: on"):T("کیل سوئیچ: خاموش","Kill Switch: off")):T("کیل سوئیچ: نامشخص","Kill Switch: unknown");SecurityNav.Foreground=new System.Windows.Media.SolidColorBrush(guardActive&&guardKnown?System.Windows.Media.Color.FromRgb(53,232,160):System.Windows.Media.Color.FromRgb(234,246,255));SecurityNav.IsEnabled=!busy&&!guardBusy;LoginGuard.Visibility=guardActive||!guardKnown?Visibility.Visible:Visibility.Collapsed;LoginGuard.IsEnabled=!busy&&!guardBusy;tray.Text=connected?"Delta VPN • Connected":"Delta VPN";}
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
    async void Update_Click(object sender,RoutedEventArgs e){
        if(updateChecking)return;
        await Contacts();
        if(closing)return;
        if(updateUrl.Length==0){MessageBox.Show(T("در حال حاضر نسخه جدیدی فعال نیست.","No enabled update is available."),"Delta VPN");return;}
        if(MessageBox.Show(T("نسخه جدید "+updateVersion+" آماده دانلود است. فایل نصبی را از گیت‌هاب رسمی دریافت می‌کنید. قبل از نصب دلتا را کامل ببندید و در صورت فعال بودن کیل سوئیچ، آن را خاموش کنید.","Version "+updateVersion+" is available from the official GitHub. Exit Delta and disable Kill Switch before installing."),"Delta VPN",MessageBoxButton.YesNo)==MessageBoxResult.Yes)Open(updateUrl);
    }
    async void Logout_Click(object sender,RoutedEventArgs e){if(busy||token==null)return;var old=token;Stop();busy=true;try{await api.Call(new{action="logout",token=old},lifetime.Token);Reset();}catch{Say(T("خروج از سرور ناموفق بود؛ دوباره تلاش کنید.","Server logout failed; retry."));}finally{busy=false;Render();}}
    void Language_Click(object sender,RoutedEventArgs e){
        english=!english;LoginCaption.Text=T("ورود به حساب دلتا","Sign in to Delta");UserLabel.Text=T("نام کاربری","Username");PassLabel.Text=T("رمز عبور","Password");LoginButton.Content=T("ورود به حساب","Sign in");LoginSupport.Content=SupportNav.Content=T("پشتیبانی","Support");LoginBuy.Content=BuyNav.Content=T("خرید اشتراک","Buy subscription");HomeNav.Content=T("صفحه اصلی","Home");ServersNav.Content=T("سرورها","Servers");DevicesNav.Content=T("دستگاه‌های من","My devices");AccountNav.Content=AccountHeader.Text=T("حساب و اشتراک","Account & subscription");NewsNav.Content=T("اعلان‌ها","News");UpdateNav.Content=T("به‌روزرسانی برنامه","App updates");LogoutNav.Content=T("خروج از حساب","Sign out");ServersHeader.Text=T("سرورهای قابل اتصال","Available servers");TimerLabel.Text=T("مدت اتصال","Connection duration");LanguageNav.Content=T("زبان","Language");PingButton.Content=T("تست پینگ  📶","Ping test  📶");QuickButton.Content=T("اتصال سریع  ⚡","Quick connect  ⚡");Say(connected?T("اتصال برقرار است","Connected"):T("برای اتصال لمس کنید","Tap to connect"));Render();
    }
    protected override void OnClosing(CancelEventArgs e){if(!closing&&connected){e.Cancel=true;Hide();return;}closing=true;connectAttempt?.Cancel();tick.Stop();lifetime.Cancel();engine.Dispose();tray.Visible=false;tray.Dispose();base.OnClosing(e);}
}