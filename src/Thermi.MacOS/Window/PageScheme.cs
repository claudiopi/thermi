using Thermi.Core.Bridge;
using WebKit;

namespace Thermi.MacOS.Window;

/// <summary>
/// The settings window's page, served to WKWebView on a scheme of thermi's own from the files the build embedded in thermi,
/// under the page's policy; WebKit asks for each file as it loads it.
/// </summary>
internal sealed class PageScheme : NSObject, IWKUrlSchemeHandler
{
    public const string Scheme = "thermi";

    /// <summary>Where the page is served from: a navigation anywhere else is refused.</summary>
    public const string Origin = Scheme + "://app/";

    [Export("webView:startURLSchemeTask:")]
    public void StartUrlSchemeTask(WKWebView webView, IWKUrlSchemeTask urlSchemeTask)
    {
        var url = urlSchemeTask.Request.Url;
        var read = Read(url.Path ?? "");
        string[] keys = ["Content-Security-Policy", "X-Content-Type-Options", "Cache-Control", "Content-Type"];
        string[] values = [PageFiles.Policy, "nosniff", "no-store", read?.Type ?? "text/plain"];
        using var headers = NSDictionary.FromObjectsAndKeys(values, keys);
        using var response = new NSHttpUrlResponse(url, read is null ? 404 : 200, "HTTP/1.1", headers);
        using var data = NSData.FromArray(read?.Content ?? []);
        urlSchemeTask.DidReceiveResponse(response);
        urlSchemeTask.DidReceiveData(data);
        urlSchemeTask.DidFinish();
    }

    [Export("webView:stopURLSchemeTask:")]
    public void StopUrlSchemeTask(WKWebView webView, IWKUrlSchemeTask urlSchemeTask)
    {
        // Each file is answered whole as it is asked, so none is ever left to stop.
    }

    /// <summary>
    /// What the file a request's path asks for holds, the page itself for none, with its type: null for one the build did
    /// not embed, which the page gets as a file it lacks.
    /// </summary>
    internal static (byte[] Content, string Type)? Read(string path)
    {
        var asked = path.TrimStart('/');
        var file = asked.Length == 0 ? PageFiles.Index : asked;
        if (PageFiles.TypeOf(file) is not { } type || typeof(PageScheme).Assembly.GetManifestResourceStream($"web/{file}") is not { } stream)
        {
            return null;
        }

        using (stream)
        using (var bytes = new MemoryStream())
        {
            stream.CopyTo(bytes);
            return (bytes.ToArray(), type);
        }
    }
}
