using System.Net;
using System.Text;

namespace Campofinale.Http;

/// <summary>自建热更新资源文件服务器：按 URL 路径映射到 hotupdate 目录，支持 Range 分块请求。</summary>
public static class HotUpdateFiles
{
    private static string _root = "";
    private static int _port = 10002;

    public static void Start(ConfigFile config)
    {
        var hu = config.hotUpdate;
        if (hu == null || !hu.enabled) return;
        _root = Path.GetFullPath(hu.directory ?? "../hotupdate");
        _port = hu.bindPort;
        Directory.CreateDirectory(_root);
        var t = new Thread(Loop) { IsBackground = true };
        t.Start();
    }

    private static void Loop()
    {
        try
        {
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://*:{_port}/");
            listener.Start();
            Logger.Print($"Hot update file server started on 0.0.0.0:{_port}, root={_root}");
            while (true)
            {
                var ctx = listener.GetContext();
                ThreadPool.QueueUserWorkItem(_ => Handle(ctx));
            }
        }
        catch (Exception ex)
        {
            Logger.PrintWarn($"Hot update file server failed: {ex.Message}");
        }
    }

    private static void Handle(HttpListenerContext ctx)
    {
        try
        {
            var req = ctx.Request;
            var res = ctx.Response;
            var urlPath = Uri.UnescapeDataString(req.Url?.AbsolutePath ?? "/");
            if (urlPath.Contains(".."))
            {
                res.StatusCode = 400;
                res.Close();
                return;
            }
            var rel = urlPath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
            var file = Path.Combine(_root, rel);
            if (!File.Exists(file))
            {
                var msg = Encoding.UTF8.GetBytes("Not found");
                res.StatusCode = 404;
                res.ContentLength64 = msg.Length;
                res.OutputStream.Write(msg, 0, msg.Length);
                res.Close();
                return;
            }

            var fi = new FileInfo(file);
            long start = 0, end = fi.Length - 1;
            bool partial = false;
            var range = req.Headers["Range"];
            if (!string.IsNullOrEmpty(range) && range.StartsWith("bytes="))
            {
                var spec = range.Substring(6).Split(',')[0].Trim();
                var parts = spec.Split('-');
                if (parts[0].Length > 0 && long.TryParse(parts[0], out var s0)) start = s0;
                if (parts.Length > 1 && parts[1].Length > 0 && long.TryParse(parts[1], out var e0)) end = e0;
                if (end >= fi.Length) end = fi.Length - 1;
                if (start > end || start >= fi.Length)
                {
                    res.StatusCode = 416;
                    res.Close();
                    return;
                }
                partial = true;
            }

            long len = end - start + 1;
            res.StatusCode = partial ? 206 : 200;
            res.ContentType = "application/octet-stream";
            res.AddHeader("Accept-Ranges", "bytes");
            if (partial) res.AddHeader("Content-Range", $"bytes {start}-{end}/{fi.Length}");
            res.ContentLength64 = len;
            if (req.HttpMethod == "HEAD")
            {
                res.Close();
                return;
            }
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            fs.Seek(start, SeekOrigin.Begin);
            var buf = new byte[65536];
            long left = len;
            while (left > 0)
            {
                int n = fs.Read(buf, 0, (int)Math.Min(buf.Length, left));
                if (n <= 0) break;
                res.OutputStream.Write(buf, 0, n);
                left -= n;
            }
            res.Close();
        }
        catch
        {
            try { ctx.Response.Abort(); } catch { }
        }
    }
}
