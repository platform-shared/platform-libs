using System.Net;
using Platform.Shared.Bff;

namespace Platform.Shared.IntegrationTests.Bff;

/// <summary>A browser of a BFF: it keeps its cookies and follows no redirect by itself.</summary>
internal sealed class BffBrowser : IDisposable
{
    private readonly CookieContainer _cookies = new();
    private readonly Uri _address;
    private readonly string _sessionCookieName;

    public BffBrowser(Uri address, string sessionCookieName, string? sessionSecret = null)
    {
        _address = address;
        _sessionCookieName = sessionCookieName;
        if (sessionSecret is not null)
        {
            _cookies.Add(address, new Cookie(sessionCookieName, sessionSecret));
        }

        Client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = _cookies, UseProxy = false })
        {
            BaseAddress = address
        };
    }

    public HttpClient Client { get; }

    /// <summary>The secret the session cookie carries, or null when the browser holds none.</summary>
    public string? SessionSecret => _cookies.GetCookies(_address)[_sessionCookieName]?.Value;

    /// <summary>
    /// An API call as the app makes it: the CSRF header set — and, for one the app makes by itself (<paramref name="background"/>),
    /// the background mark.
    /// </summary>
    public Task<HttpResponseMessage> GetApiAsync(string path, bool background = false)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        request.Headers.Add(CsrfHeaderMiddleware.HeaderName, CsrfHeaderMiddleware.HeaderValue);
        if (background)
        {
            request.Headers.Add(BffRequests.BackgroundHeader, "1");
        }

        return Client.SendAsync(request);
    }

    public void Dispose() => Client.Dispose();
}
