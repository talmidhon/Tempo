using System.Net.Http;

namespace Tempo;

/// <summary>הגרסה שרצה, היומן והעדכון של התוכנה.</summary>
internal static class AppInfo
{
    public static readonly KitApp Identity = KitIdentity.For(Versions.Normalize(typeof(AppInfo).Assembly.GetName().Version ?? new(0, 0)));
    public static string DisplayVersion => Identity.Version.ToString(Identity.Version.Revision > 0 ? 4 : 3);
    public static readonly LogFile Log = new(Path.Combine(Settings.DataDir, "tempo.log"), Identity, AppContext.BaseDirectory);
    public static readonly UpdateService Updates = new(CreateClient(), Identity, Log.Write);

    private static HttpClient CreateClient()
    {
        var http = new HttpClient(new NetTrace(Log, new HttpClientHandler())) { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Tempo-Updater");
        return http;
    }
}
