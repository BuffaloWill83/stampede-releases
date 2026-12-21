// Stampede Companion 3 (Buffalo Studios): the quiet part. Runs as a Windows service on the Plex computer and
// takes files from Stampede straight into your Plex library folders. No folder is ever shared.
//
//   GET  /stampede/hello    who this is (no code needed, nothing private)
//   POST /stampede/pair     X-Plex-Token of this Plex server's OWNER -> the pairing code (so nobody types one)
//   Everything else needs X-Stampede-Code:
//   POST roots | stat | list | prepare | remove | fetch,  PUT file
//
// Rules: home-network addresses only; only inside the ticked folders; only media and subtitle files; never
// overwrites; removes or hands back only files it put there itself (Undo), and only while they're unchanged.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace StampedeCompanion
{
    public class Folder { public string path; public string kind; }

    public class Config
    {
        public List<Folder> folders = new List<Folder>();
        public string code = "";
        public int port = 32470;

        public static Config Load(string file)
        {
            var c = new Config();
            var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(file));
            object v;
            if (d.TryGetValue("code", out v)) c.code = (v ?? "") + "";
            if (d.TryGetValue("port", out v) && v != null) c.port = Convert.ToInt32(v);
            if (d.TryGetValue("folders", out v))
            {
                var many = v as System.Collections.IEnumerable;
                if (v is string) c.folders.Add(new Folder { path = (string)v, kind = "" });
                else if (many != null)
                    foreach (var f in many)
                    {
                        var o = f as Dictionary<string, object>;
                        if (o != null) c.folders.Add(new Folder { path = o["path"] + "", kind = o.ContainsKey("kind") ? o["kind"] + "" : "" });
                        else c.folders.Add(new Folder { path = f + "", kind = "" });      // Companion 2's list
                    }
            }
            return c;
        }

        public void Save(string file)
        {
            string tmp = file + ".tmp";
            File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(new { folders, code, port }));
            if (File.Exists(file)) File.Delete(file);
            File.Move(tmp, file);
        }
    }

    public class Refuse : Exception
    {
        public int Status;
        public Refuse(int status, string why) : base(why) { Status = status; }
    }

    public class Agent
    {
        public const string Version = "3.1";
        const int Chunk = 1024 * 1024;
        static readonly HashSet<string> Allowed = new HashSet<string>((
            ".mkv .mp4 .m4v .avi .mov .wmv .ts .m2ts .mts .mpg .mpeg .webm .flv .vob .ogv .ogm .divx .3gp .asf .rmvb .rm .iso " +
            ".mp3 .m4a .m4b .flac .ogg .oga .opus .wma .aac .wav .alac .aiff .aif .ape .wv .ac3 .eac3 .dts .mka " +
            ".srt .ass .ssa .sub .idx .vtt .smi .sup .lrc .nfo .jpg .jpeg .png").Split(' '), StringComparer.OrdinalIgnoreCase);

        readonly string dir;
        readonly string plex;
        readonly string prefix;
        HttpListener listener;
        readonly object gate = new object();
        readonly HashSet<string> writing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, KeyValuePair<int, DateTime>> failures = new Dictionary<string, KeyValuePair<int, DateTime>>();

        public Agent(string dataDir, string plexUrl = "http://127.0.0.1:32400", string testPrefix = null)
        { dir = dataDir; plex = plexUrl; prefix = testPrefix; }

        string ConfigFile { get { return Path.Combine(dir, "config.json"); } }
        string SentFile { get { return Path.Combine(dir, "sent.jsonl"); } }
        string LogFile { get { return Path.Combine(dir, "companion.log"); } }
        Config Cfg() { return Config.Load(ConfigFile); }

        public void Log(string m)
        {
            try
            {
                lock (gate)
                {
                    var f = new FileInfo(LogFile);
                    if (f.Exists && f.Length > 2000000) { File.Delete(LogFile + ".old"); File.Move(LogFile, LogFile + ".old"); }
                    File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + m + Environment.NewLine);
                }
            }
            catch { }
        }

        public void Start()
        {
            for (int i = 0; ; i++)
            {
                listener = new HttpListener();
                listener.Prefixes.Add(prefix ?? "http://+:" + Cfg().port + "/stampede/");
                try { listener.Start(); break; }
                catch (HttpListenerException) { if (i >= 12) throw; Thread.Sleep(1000); }      // an older one is still closing
            }
            Log("Companion " + Version + " is ready");
            var t = new Thread(Loop) { IsBackground = true };
            t.Start();
        }

        public void Stop() { try { listener.Stop(); listener.Close(); } catch { } }

        void Loop()
        {
            while (listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = listener.GetContext(); }
                catch (Exception) { if (!listener.IsListening) return; Thread.Sleep(200); continue; }
                ThreadPool.QueueUserWorkItem(_ => { try { Handle(ctx); } catch (Exception e) { Log("error: " + e); } });
            }
        }

        // ------------------------------------------------------------ who may ask
        public static bool HomeAddress(IPAddress a)
        {
            if (IPAddress.IsLoopback(a)) return true;
            string s = Regex.Replace(a.ToString(), "^::ffff:", "", RegexOptions.IgnoreCase);
            return Regex.IsMatch(s, @"^(10\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.|127\.|fe80:)", RegexOptions.IgnoreCase);
        }

        static bool Same(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b) || a.Length != b.Length) return false;
            int d = 0;
            for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }

        void NotTooMany(string ip)
        {
            lock (failures)
            {
                KeyValuePair<int, DateTime> f;
                if (failures.TryGetValue(ip, out f) && f.Key >= 5)
                {
                    if ((DateTime.UtcNow - f.Value).TotalSeconds < 60) throw new Refuse(429, "wait a minute");
                    failures.Remove(ip);
                }
            }
        }

        void Failed(string ip)
        {
            lock (failures)
            {
                KeyValuePair<int, DateTime> f;
                failures.TryGetValue(ip, out f);
                failures[ip] = new KeyValuePair<int, DateTime>(f.Key + 1, DateTime.UtcNow);
            }
        }

        int AskPlex(string token)
        {
            var r = (HttpWebRequest)WebRequest.Create(plex + "/:/prefs");      // only the server's owner may read this
            r.Headers["X-Plex-Token"] = token;
            r.Timeout = 8000;
            r.Proxy = null;
            try { using (var a = (HttpWebResponse)r.GetResponse()) return (int)a.StatusCode; }
            catch (WebException e)
            {
                var a = e.Response as HttpWebResponse;
                if (a == null) return 0;
                using (a) return (int)a.StatusCode;
            }
        }

        bool Owner(string token)
        {
            if (string.IsNullOrEmpty(token) || !Regex.IsMatch(token, @"^[A-Za-z0-9_\-\.]{8,2000}$")) return false;
            // A made-up token must be turned away first; if Plex lets anyone in, this check proves nothing.
            if (AskPlex("not-a-token-" + Guid.NewGuid().ToString("N").Substring(0, 8)) == 200) return false;
            return AskPlex(token) == 200;
        }

        // ------------------------------------------------------------ where files may go
        static string Native(string p) { return Path.DirectorySeparatorChar == '/' ? p.Replace('\\', '/') : p.Replace('/', '\\'); }
        static string Trim(string p) { return p.Length > 1 ? p.TrimEnd('\\', '/') : p; }

        static bool Under(string full, string root)
        {
            root = Trim(root);
            return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        string Safe(string raw, Config cfg, bool rootOk)
        {
            string p = Native(raw ?? "");
            bool win = Path.DirectorySeparatorChar == '\\';
            if (p.Length == 0 || p.IndexOf('\0') >= 0 || !Path.IsPathRooted(p) || p.StartsWith("\\\\")
                || (win && (p.Length < 3 || p[1] != ':' || p[2] != '\\' || p.IndexOf(':', 2) >= 0)))
                throw new Refuse(403, "that isn't one of the library folders");
            foreach (var part in p.Split('\\', '/'))
                if (part == ".." || part == "." || (win && part.Length > 0 && (part.EndsWith(".") || part.EndsWith(" "))
                    && !Directory.Exists(p)))
                    throw new Refuse(403, "that folder name can't be used");
            string full = Trim(Path.GetFullPath(p));
            foreach (var f in cfg.folders)
            {
                string root = Trim(Path.GetFullPath(Native(f.path)));
                if (Under(full, root) || (rootOk && string.Equals(full, root, StringComparison.OrdinalIgnoreCase)))
                {
                    // a link inside the library must not lead out of it
                    for (string d = Path.GetDirectoryName(full); d != null && Under(d, root); d = Path.GetDirectoryName(d))
                        if (Directory.Exists(d) && (File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0)
                            throw new Refuse(403, "that folder is a link to somewhere else");
                    return full;
                }
            }
            throw new Refuse(403, "that isn't one of the library folders");
        }

        static long Free(string path)
        {
            try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))).AvailableFreeSpace; } catch { return -1; }
        }

        static string Header(HttpListenerContext c, string name)
        {
            string v = c.Request.Headers[name];
            return v == null ? null : Uri.UnescapeDataString(v);
        }

        void Prepare(string full, long size)
        {
            if (!Allowed.Contains(Path.GetExtension(full))) throw new Refuse(415, "only video, audio and subtitle files can be sent");
            if (File.Exists(full) || Directory.Exists(full)) throw new Refuse(409, Path.GetFileName(full) + " is already there");
            long free = Free(full);
            if (free >= 0 && free < size + 200L * 1024 * 1024) throw new Refuse(507, "not enough room on that drive");
        }

        // ------------------------------------------------------------ files
        object Receive(HttpListenerContext ctx, Config cfg)
        {
            string full = Safe(Header(ctx, "X-Stampede-Path"), cfg, false);
            long size = ctx.Request.ContentLength64;
            if (size < 0) throw new Refuse(411, "size missing");
            Prepare(full, size);
            lock (writing) if (!writing.Add(full)) throw new Refuse(409, "that file is already being sent");
            string part = full + ".stampede-part";
            var made = new List<string>();
            try
            {
                string parent = Path.GetDirectoryName(full);
                for (string d = parent; !Directory.Exists(d); d = Path.GetDirectoryName(d)) made.Add(d);
                Directory.CreateDirectory(parent);
                string sum;
                long got = 0;
                using (var sha = SHA256.Create())
                using (var fo = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, Chunk))
                {
                    var buf = new byte[Chunk];
                    int n;
                    var body = ctx.Request.InputStream;
                    while (got < size && (n = body.Read(buf, 0, (int)Math.Min(buf.Length, size - got))) > 0)
                    {
                        fo.Write(buf, 0, n);
                        sha.TransformBlock(buf, 0, n, null, 0);
                        got += n;
                    }
                    sha.TransformFinalBlock(new byte[0], 0, 0);
                    fo.Flush(true);
                    sum = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                }
                if (got != size) throw new Refuse(400, "the file didn't arrive whole");
                string want = Header(ctx, "X-Stampede-Mtime");
                long secs;
                if (long.TryParse(want, out secs) && secs > 0 && secs < 32000000000L)
                    File.SetLastWriteTimeUtc(part, new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(secs));
                File.Move(part, full);                                      // fails if something got there first
                var info = new FileInfo(full);
                Remember(full, info.Length, sum, made);
                Log("received " + full + " (" + size / 1048576 + " MB)");
                return new { size = got, sha256 = sum };
            }
            catch
            {
                try { File.Delete(part); } catch { }
                foreach (var d in made) try { Directory.Delete(d); } catch { }        // only when empty
                throw;
            }
            finally { lock (writing) writing.Remove(full); }
        }

        void Remember(string path, long size, string sha, List<string> made)
        {
            lock (gate)
                File.AppendAllText(SentFile, new JavaScriptSerializer().Serialize(new { path, size, sha256 = sha, made }) + "\n");
        }

        Dictionary<string, object> Mine(string full)
        {
            Dictionary<string, object> hit = null;
            lock (gate)
            {
                if (File.Exists(SentFile))
                    foreach (var line in File.ReadAllLines(SentFile))
                    {
                        if (line.Trim().Length == 0) continue;
                        try
                        {
                            var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(line);
                            if (string.Equals(d["path"] + "", full, StringComparison.OrdinalIgnoreCase)) hit = d;
                        }
                        catch { }
                    }
            }
            if (hit == null) throw new Refuse(403, "Stampede didn't put that file there");
            if (!File.Exists(full)) throw new Refuse(404, "that file isn't there any more");
            if (new FileInfo(full).Length != Convert.ToInt64(hit["size"])) throw new Refuse(409, "that file has changed since it was sent");
            return hit;
        }

        object Remove(HttpListenerContext ctx, Config cfg)
        {
            string full = Safe(Header(ctx, "X-Stampede-Path"), cfg, false);
            var hit = Mine(full);
            string sum;
            using (var sha = SHA256.Create())
            using (var fi = File.OpenRead(full)) sum = BitConverter.ToString(sha.ComputeHash(fi)).Replace("-", "").ToLowerInvariant();
            if (sum != hit["sha256"] + "") throw new Refuse(409, "that file has changed since it was sent");
            File.Delete(full);
            var made = hit["made"] as System.Collections.IEnumerable;
            if (made != null)
                foreach (var d in made) try { Directory.Delete(d + ""); } catch { }   // folders made for it, only when empty
            Log("undo: removed " + full);
            return new { removed = true };
        }

        void Fetch(HttpListenerContext ctx, Config cfg)
        {
            string full = Safe(Header(ctx, "X-Stampede-Path"), cfg, false);
            var hit = Mine(full);
            using (var fi = File.OpenRead(full))
            {
                ctx.Response.StatusCode = 200;
                ctx.Response.ContentType = "application/octet-stream";
                ctx.Response.ContentLength64 = fi.Length;
                ctx.Response.Headers["X-Stampede-Sha256"] = hit["sha256"] + "";
                fi.CopyTo(ctx.Response.OutputStream, Chunk);
            }
            ctx.Response.Close();
        }

        // ------------------------------------------------------------ requests
        void Reply(HttpListenerContext ctx, int status, object body)
        {
            byte[] b = Encoding.UTF8.GetBytes(new JavaScriptSerializer { MaxJsonLength = 50000000 }.Serialize(body));
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = "application/json";
            ctx.Response.ContentLength64 = b.Length;
            ctx.Response.OutputStream.Write(b, 0, b.Length);
            ctx.Response.Close();
        }

        void Handle(HttpListenerContext ctx)
        {
            string what = "";
            try
            {
                var addr = ctx.Request.RemoteEndPoint.Address;
                string ip = addr.ToString();
                if (!HomeAddress(addr)) throw new Refuse(403, "home network only");
                if (ctx.Request.Headers["Origin"] != null) throw new Refuse(403, "not for web pages");
                what = ctx.Request.Url.AbsolutePath.TrimEnd('/').Split('/').Last();
                if (what == "hello")
                {
                    Reply(ctx, 200, new { app = "Stampede Companion", version = Version, computer = Environment.MachineName, open = false, files = true });
                    return;
                }
                if (ctx.Request.HttpMethod != (what == "file" ? "PUT" : "POST")) throw new Refuse(405, "wrong kind of request");
                NotTooMany(ip);
                var cfg = Cfg();
                if (what == "pair")
                {
                    if (!Owner(ctx.Request.Headers["X-Plex-Token"])) { Failed(ip); Log("pairing refused for " + ip); throw new Refuse(401, "not this Plex server's owner"); }
                    Log("paired with " + ip);
                    Reply(ctx, 200, new { code = cfg.code });
                    return;
                }
                if (!Same((ctx.Request.Headers["X-Stampede-Code"] + "").ToUpperInvariant(), cfg.code.ToUpperInvariant()))
                { Failed(ip); Log("wrong code from " + ip); throw new Refuse(401, "wrong pairing code"); }
                lock (failures) failures.Remove(ip);
                switch (what)
                {
                    case "close": Reply(ctx, 200, new { open = false }); break;            // Stampede 3.5's pairing check
                    case "open": case "keepalive": throw new Refuse(426, "update Stampede: this Companion doesn't share folders");
                    case "roots":
                        Reply(ctx, 200, new { computer = Environment.MachineName, folders = cfg.folders.Select(f => new {
                            f.path, f.kind, ready = Directory.Exists(Native(f.path)), free = Free(Native(f.path)) }).ToList() });
                        break;
                    case "stat":
                        {
                            string p = Safe(Header(ctx, "X-Stampede-Path"), cfg, true);
                            bool isDir = Directory.Exists(p), isFile = File.Exists(p);
                            Reply(ctx, 200, new { exists = isDir || isFile, dir = isDir, size = isFile ? new FileInfo(p).Length : 0 });
                            break;
                        }
                    case "list":
                        {
                            string p = Safe(Header(ctx, "X-Stampede-Path"), cfg, true);
                            if (!Directory.Exists(p)) throw new Refuse(404, "that folder isn't there");
                            Reply(ctx, 200, new { dirs = new DirectoryInfo(p).GetDirectories().Where(d => (d.Attributes & (FileAttributes.System | FileAttributes.ReparsePoint)) == 0)
                                .Select(d => d.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList() });
                            break;
                        }
                    case "prepare":
                        {
                            long size;
                            long.TryParse(ctx.Request.Headers["X-Stampede-Size"], out size);
                            Prepare(Safe(Header(ctx, "X-Stampede-Path"), cfg, false), size);
                            Reply(ctx, 200, new { ok = true });
                            break;
                        }
                    case "file": Reply(ctx, 201, Receive(ctx, cfg)); break;
                    case "remove": Reply(ctx, 200, Remove(ctx, cfg)); break;
                    case "fetch": Fetch(ctx, cfg); break;
                    default: throw new Refuse(404, "unknown");
                }
            }
            catch (Refuse r) { try { Reply(ctx, r.Status, new { error = r.Message }); } catch { try { ctx.Response.Abort(); } catch { } } }
            catch (Exception e)
            {
                Log(what + " failed: " + e.Message);
                try { Reply(ctx, 500, new { error = e.Message }); } catch { try { ctx.Response.Abort(); } catch { } }
            }
        }
    }
}
