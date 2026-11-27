using System.Net;
using Platform.Shared.Bff;

namespace Platform.Shared.IntegrationTests.Bff;

/// <summary>A browser of a BFF: it keeps its cookies and follows no redirect by itself.</summary>
internal sealed class BffBrowser : IDisposable
{
    private readonly CookieContainer _cookies = new();
    private readonly Uri _address;

    public BffBrowser(Uri address)
    {
        _address = address;
        Client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = _cookies, UseProxy = false })
        {
            BaseAddress = address
        };
    }

    public HttpClient Client { get; }

    /// <summary>The secret the session cookie carries, or null when the browser holds none.</summary>
    public string? SessionSecret => _cookies.GetCookies(_address)[BffTestHost.Application.SessionCookieName]?.Value;

    /// <summary>An API call as the app makes it: the CSRF header set.</summary>
    public Task<HttpResponseMessage> GetApiAsync(string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        request.Headers.Add(CsrfHeaderMiddleware.HeaderName, CsrfHeaderMiddleware.HeaderValue);
        return Client.SendAsync(request);
    }

    public void Dispose() => Client.Dispose();
}
