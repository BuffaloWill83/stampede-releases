// Stampede Companion 3 (Buffalo Studios): the installer and the service wrapper. The window is in Window.cs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Xml;
using Microsoft.Win32;

[assembly: AssemblyTitle("Stampede Companion")]
[assembly: AssemblyProduct("Stampede Companion")]
[assembly: AssemblyCompany("Buffalo Studios")]
[assembly: AssemblyVersion("3.1.0.0")]
[assembly: AssemblyFileVersion("3.1.0.0")]

namespace StampedeCompanion
{
    class Service : ServiceBase
    {
        Agent agent;
        public Service() { ServiceName = Setup.ServiceId; }
        protected override void OnStart(string[] args) { agent = new Agent(Setup.Data); agent.Start(); }
        protected override void OnStop() { if (agent != null) agent.Stop(); }
    }

    static class Setup
    {
        public const string ServiceId = "StampedeCompanion", Title = "Stampede Companion";
        public static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "StampedeCompanion");
        public static readonly string App = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Title);
        public static readonly string Exe = Path.Combine(App, Title + ".exe");
        public static string ConfigFile { get { return Path.Combine(Data, "config.json"); } }

        public static string Run(string file, string args, bool must)
        {
            var i = new ProcessStartInfo(file, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = Process.Start(i))
            {
                var err = new StringBuilder();
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) err.AppendLine(e.Data); };
                p.BeginErrorReadLine();
                string o = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if (must && p.ExitCode != 0) throw new Exception(Path.GetFileName(file) + ": " + (o + " " + err).Trim());
                return o;
            }
        }

        static void PowerShell(string script)
        {
            Run("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script)), false);
        }

        public static ServiceController Find() { return ServiceController.GetServices().FirstOrDefault(s => s.ServiceName == ServiceId); }

        static string Token()
        {
            const string sub = @"Software\Plex, Inc.\Plex Media Server";
            var keys = new List<Func<RegistryKey>> { () => Registry.CurrentUser.OpenSubKey(sub), () => Registry.LocalMachine.OpenSubKey(sub) };
            foreach (var u in Registry.Users.GetSubKeyNames()) { string sid = u; keys.Add(() => Registry.Users.OpenSubKey(sid + "\\" + sub)); }
            foreach (var k in keys)
                try { using (var r = k()) { var t = r == null ? null : r.GetValue("PlexOnlineToken") as string; if (!string.IsNullOrEmpty(t)) return t; } } catch { }
            return "";
        }

        public static List<Folder> PlexFolders()
        {
            var r = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:32400/library/sections");
            r.Headers["X-Plex-Token"] = Token();
            r.Accept = "application/xml"; r.Timeout = 10000; r.Proxy = null;
            var doc = new XmlDocument();
            using (var a = r.GetResponse()) using (var s = a.GetResponseStream()) doc.Load(s);
            var found = new List<Folder>();
            foreach (XmlElement d in doc.SelectNodes("//Directory"))
                foreach (XmlElement l in d.SelectNodes("Location"))
                {
                    string kind = d.GetAttribute("type") == "show" ? "tv" : d.GetAttribute("type") == "movie" ? "movie" : d.GetAttribute("type") == "artist" ? "music" : "other";
                    string p = l.GetAttribute("path");
                    if (p != "" && !found.Any(f => string.Equals(f.path, p, StringComparison.OrdinalIgnoreCase))) found.Add(new Folder { path = p, kind = kind });
                }
            return found;
        }

        public static string NewCode()
        {
            const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            var b = new byte[8];
            using (var g = RandomNumberGenerator.Create()) g.GetBytes(b);
            string c = new string(b.Select(x => chars[x % chars.Length]).ToArray());
            return c.Substring(0, 4) + "-" + c.Substring(4);
        }

        // Companion 2 (scripts): its startup task, its shares and any firewall change it had open are undone.
        const string Old = @"
$ErrorActionPreference='SilentlyContinue'
Stop-ScheduledTask -TaskName 'Stampede Companion'
Unregister-ScheduledTask -TaskName 'Stampede Companion' -Confirm:$false
Get-CimInstance Win32_Process -Filter ""Name='powershell.exe'"" | Where-Object { $_.CommandLine -like '*CompanionAgent.ps1*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }
$d = Join-Path $env:ProgramData 'StampedeCompanion'
$st = Join-Path $d 'open-state.json'
if (Test-Path -LiteralPath $st) {
  foreach ($r in (Get-Content -LiteralPath $st -Raw | ConvertFrom-Json).rules) { Set-NetFirewallRule -Name $r.Name -Enabled $r.Enabled }
  Remove-Item -LiteralPath $st -Force
}
Get-SmbShare | Where-Object { $_.Description -in 'Opened by Stampede Companion','Shared by Stampede Companion','Shared by Stampede setup' } | ForEach-Object { Remove-SmbShare -Name $_.Name -Force }
Remove-Item -LiteralPath (Join-Path $d 'CompanionAgent.ps1') -Force
";
        const string HomeNetwork = @"
$ErrorActionPreference='SilentlyContinue'
$i = (Get-NetIPConfiguration | Where-Object { $_.IPv4DefaultGateway -and $_.IPv4Address.IPAddress -match '^(10\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.)' -and $_.InterfaceAlias -notmatch 'Tailscale|Nord|VPN|vEthernet' }).InterfaceIndex
foreach ($x in $i) { Get-NetConnectionProfile -InterfaceIndex $x | Where-Object NetworkCategory -eq 'Public' | Set-NetConnectionProfile -NetworkCategory Private }
";

        static void StopService()
        {
            using (var s = Find())
            {
                if (s == null || s.Status == ServiceControllerStatus.Stopped) return;
                try { s.Stop(); } catch { }
                s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
            }
        }

        public static string Install(List<Folder> folders, Action<string> say)
        {
            say("Putting away the older Companion, if there is one...");
            PowerShell(Old);
            StopService();
            Directory.CreateDirectory(Data);
            Run("icacls.exe", "\"" + Data + "\" /inheritance:r /grant:r *S-1-5-32-544:(OI)(CI)F *S-1-5-18:(OI)(CI)F /Q", false);
            var cfg = new Config();
            if (File.Exists(ConfigFile)) try { cfg = Config.Load(ConfigFile); } catch { cfg = new Config(); }
            if (string.IsNullOrEmpty(cfg.code)) cfg.code = NewCode();
            cfg.folders = folders;
            cfg.Save(ConfigFile);

            string me = Assembly.GetExecutingAssembly().Location;
            foreach (var other in Process.GetProcessesByName(Title))           // an older window left open would block the update
                try { if (other.Id != Process.GetCurrentProcess().Id && string.Equals(other.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase)) { other.Kill(); other.WaitForExit(5000); } } catch { }
            Directory.CreateDirectory(App);
            if (!string.Equals(me, Exe, StringComparison.OrdinalIgnoreCase))
                for (int i = 0; ; i++)
                    try { File.Copy(me, Exe, true); break; }
                    catch (IOException) { if (i > 15) throw new Exception("Close any other Stampede Companion window and press Set up again."); Thread.Sleep(500); }

            say("Starting it with Windows...");
            bool there;
            using (var s = Find()) there = s != null;
            if (!there) Run("sc.exe", "create " + ServiceId + " binPath= \"\\\"" + Exe + "\\\" --service\" start= auto DisplayName= \"" + Title + "\"", true);
            Run("sc.exe", "description " + ServiceId + " \"Takes files from Stampede on your other PC into your Plex library folders.\"", false);
            Run("sc.exe", "failure " + ServiceId + " reset= 86400 actions= restart/5000/restart/30000/restart/60000", false);
            PowerShell(HomeNetwork);
            Run("netsh.exe", "advfirewall firewall delete rule name=\"" + Title + "\"", false);
            Run("netsh.exe", "advfirewall firewall add rule name=\"" + Title + "\" dir=in action=allow protocol=TCP localport=" + cfg.port + " profile=private remoteip=localsubnet", true);
            Shortcut(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));
            Shortcut(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms));
            using (var s = Find()) { s.Start(); s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30)); }
            if (!Answers(cfg.port)) throw new Exception("It started but isn't answering. The log is in " + Data + ".");
            return cfg.code;
        }

        public static bool Answers(int port)
        {
            for (int i = 0; i < 10; i++)
            {
                try
                {
                    var r = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/stampede/hello");
                    r.Timeout = 2000; r.Proxy = null;
                    using (var a = r.GetResponse()) using (var t = new StreamReader(a.GetResponseStream()))
                        if (t.ReadToEnd().Contains("\"files\":true")) return true;
                }
                catch { }
                Thread.Sleep(400);
            }
            return false;
        }

        static void Shortcut(string where)
        {
            try
            {
                var t = Type.GetTypeFromProgID("WScript.Shell");
                object sh = Activator.CreateInstance(t);
                object l = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { Path.Combine(where, Title + ".lnk") });
                var lt = l.GetType();
                lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, l, new object[] { Exe });
                lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, l, new object[] { App });
                lt.InvokeMember("Description", BindingFlags.SetProperty, null, l, new object[] { "Takes files from Stampede into your Plex library" });
                lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, l, null);
            }
            catch { }
        }

        public static void Remove()
        {
            PowerShell(Old);
            StopService();
            Run("sc.exe", "delete " + ServiceId, false);
            Run("netsh.exe", "advfirewall firewall delete rule name=\"" + Title + "\"", false);
            foreach (var d in new[] { Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.CommonPrograms })
                try { File.Delete(Path.Combine(Environment.GetFolderPath(d), Title + ".lnk")); } catch { }
            try { Directory.Delete(Data, true); } catch { }
            if (string.Equals(Assembly.GetExecutingAssembly().Location, Exe, StringComparison.OrdinalIgnoreCase))
                Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 4 127.0.0.1 >nul & rmdir /s /q \"" + App + "\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() });
            else try { Directory.Delete(App, true); } catch { }
        }
    }

    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--service") { ServiceBase.Run(new Service()); return 0; }
            if (args.Length == 4 && args[0] == "--test")                 // --test <data folder> <prefix> <plex address>
            {
                new Agent(args[1], args[3], args[2]).Start();
                Thread.Sleep(Timeout.Infinite);
            }
            if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator) && !args.Contains("--look"))
            {
                try { Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location) { Verb = "runas", UseShellExecute = true }); }
                catch { MessageBox.Show("Stampede Companion needs your OK in the Windows permission box to set itself up. Open it again and choose Yes.", "Stampede Companion"); }
                return 0;
            }
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.Run(new Window());
            return 0;
        }
    }
}
