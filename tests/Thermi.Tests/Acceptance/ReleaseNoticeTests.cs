using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.Releases;
using Thermi.Core.Releases;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Core.Updates;

namespace Thermi.Tests.Acceptance;

/// <summary>Spec 016: a release build with no channel tells of a newer release on GitHub, in the menus and About.</summary>
public sealed class ReleaseNoticeTests : IDisposable
{
    private static readonly DateTimeOffset Started = new(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);

    private readonly string _folder = Directory.CreateTempSubdirectory("thermi-release-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // Only a build that tells releases asks, with no channel and asks not turned off; then a day after its last ask, never
    // sooner than 5 minutes after the overlay starts, and an ask after the start, as a clock set back leaves, counts as none.
    [Theory] // Rows: each is one operand of Asks, or a last ask either side of a day, or one from a clock set back
    [InlineData(false, false, false, null, null)]
    [InlineData(true, true, false, null, null)]
    [InlineData(true, false, true, 30, null)]
    [InlineData(true, false, false, null, 5)]
    [InlineData(true, false, false, 23 * 60, 60)]
    [InlineData(true, false, false, 25 * 60, 5)]
    [InlineData(true, false, false, -60, 5)]
    public void TheNoticeAsksOnceADayWithNoChannel(bool tells, bool channel, bool turnedOff, int? askedMinutesAgo, int? nextInMinutes)
    {
        var asks = ReleaseNotice.Asks(tells, channel, turnedOff);
        var lastAsk = askedMinutesAgo is { } ago ? Started.AddMinutes(-ago) : (DateTimeOffset?)null;
        var news = new ReleaseNews(lastAsk, new ReleaseVersion(0, 9, 5));

        Assert.Equal(nextInMinutes is { } next ? Started.AddMinutes(next) : null, ReleaseNotice.Next(asks, Started, lastAsk, Started));
        var macState = UpdateState.Read(turnedOff ? "{\"autoUpdates\":false}" : tells ? "{\"autoUpdates\":true}" : null);
        Assert.Equal(turnedOff, UpdatePolicy.OnMac(built: false, macState).OffByChoice);
        Assert.Equal(asks ? new ReleaseVersion(0, 9, 5) : null, ReleaseNotice.Newer(asks, news, "0.9.4"));
    }

    // GitHub's answer tells a version only as a 200 of at most 1 MB whose tag_name is v and a version; above the running one it is told.
    [Theory] // Rows: each is one operand of Read, or a version either side of the running one, or a bug: a lone surrogate
    [InlineData(200, "{\"tag_name\":\"v0.9.5\",\"name\":\"thermi 0.9.5\"}", "0.9.5", true)]
    [InlineData(200, "{\"tag_name\":\"v0.9.4\"}", "0.9.4", false)]
    [InlineData(200, "{\"tag_name\":\"v0.9.3\"}", "0.9.3", false)]
    [InlineData(200, "{\"tag_name\":\"0.9.5\"}", null, false)]
    [InlineData(200, "[\"v0.9.5\"]", null, false)]
    [InlineData(200, "not json", null, false)]
    [InlineData(200, "{\"tag_name\":\"v\\ud800\"}", null, false)]
    [InlineData(200, "huge", null, false)]
    [InlineData(403, "{\"tag_name\":\"v0.9.5\"}", null, false)]
    public void TheLatestReleaseIsReadFromGitHub(int status, string body, string? read, bool told)
    {
        var bytes = Encoding.UTF8.GetBytes(body == "huge" ? $"{{\"tag_name\":\"v0.9.5\",\"body\":\"{new string('x', ReleaseNotice.Longest)}\"}}" : body);

        var version = ReleaseNotice.Read(status, bytes);

        Assert.Equal(read, version?.ToString());
        var newer = ReleaseNotice.Newer(asks: true, new ReleaseNews(Started, version), "0.9.4");
        Assert.Equal(told, newer is not null);
        Assert.Equal(told ? "https://github.com/claudiopi/thermi/releases/tag/v0.9.5" : null, newer is null ? null : ReleaseNotice.Page(newer).ToString());
    }

    [Fact]
    public async Task TheNoticeAsksGitHubOnceADay()
    {
        var time = new FakeTimeProvider(Started);
        using var github = new FakeGitHub("{\"tag_name\":\"v0.9.5\"}");
        var file = Path.Combine(_folder, "release.json");
        var (watch, other, off) = (Watch(time, github, file), Watch(time, github, file), Watch(time, github, file, asks: false));

        await watch.AskIfDueAsync(CancellationToken.None);
        Assert.Equal(ReleaseNotice.FirstWait, watch.NextWait());
        time.Advance(ReleaseNotice.FirstWait);
        await watch.AskIfDueAsync(CancellationToken.None);
        await watch.AskIfDueAsync(CancellationToken.None);
        await other.AskIfDueAsync(CancellationToken.None);
        Assert.Equal((1, new ReleaseVersion(0, 9, 5), ReleaseNotice.Every), (github.Asked.Count, other.Newer, watch.NextWait()));

        // A day on, one turned off asks nothing and shows nothing, though due, and its loop waits a day before it looks again.
        time.Advance(ReleaseNotice.Every);
        await off.AskIfDueAsync(CancellationToken.None);
        Assert.Equal((1, null, ReleaseNotice.Every), (github.Asked.Count, off.Newer, off.NextWait()));

        // Started again, it keeps what it found; a file it cannot read now leaves what it had, so it asks no sooner.
        var again = Watch(time, github, file);
        Assert.Equal(new ReleaseVersion(0, 9, 5), again.Newer);
        time.Advance(ReleaseNotice.FirstWait);
        await again.AskIfDueAsync(CancellationToken.None);
        using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await again.AskIfDueAsync(CancellationToken.None);
        }

        Assert.Equal(2, github.Asked.Count);

        // A failed ask counts as one, and what was found before stays.
        github.Status = HttpStatusCode.Forbidden;
        time.Advance(ReleaseNotice.Every);
        await again.AskIfDueAsync(CancellationToken.None);
        Assert.Equal((new ReleaseVersion(0, 9, 5), ReleaseNotice.Every), (again.Newer, again.NextWait()));

        Assert.Equal(3, github.Asked.Count);
        Assert.All(github.Asked, request =>
        {
            Assert.Equal(ReleaseNotice.Latest, request.RequestUri);
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("thermi", request.Headers.UserAgent.ToString());
            Assert.Equal("application/vnd.github+json", request.Headers.Accept.ToString());
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("Cookie"));
        });
    }

    // Only a version above the running one shows, in thermi's menu and each overlay's above Exit, and in About as a link.
    [Theory]
    [InlineData("0.9.5", true)]
    [InlineData(null, false)]
    public void ANewerVersionShowsInTheMenusAndAbout(string? found, bool shown)
    {
        var newer = ReleaseNotice.Newer(asks: true, new ReleaseNews(Started, ReleaseVersion.Parse(found)), "0.9.4");
        var state = new MenuState(false, false, ServiceState.Running, null, []) { Released = newer };
        // Turned off at install, as nothing then shows, About still says so and offers to turn the asks back on.
        var policy = new UpdatePolicy(Built: false, TurnedOff: false, Manifest.Stable, OffByChoice: !shown) { Tells = true };
        var line = ReleaseNotice.Line(UpdateStatus.Of(policy, new UpdateState(), Started), newer);

        foreach (var (rows, overlay) in new[] { (Menus.Thermis(ThermiConfig.New, state), (int?)null), (Menus.OfOverlay(ThermiConfig.New, 0, state), 0) })
        {
            var update = rows.SkipLast(1).LastOrDefault(row => row.Entry == MenuEntry.Update);
            Assert.Equal((shown, MenuEntry.Exit), (update is not null && rows[^2] == update, rows[^1].Entry));
            var place = new MenuPlace(ThermiConfig.New, Texts.English, CultureInfo.InvariantCulture, overlay);
            Assert.Equal(shown, update is not null && MenuTexts.TextOf(update, place, submenu: false).Contains("0.9.5", StringComparison.Ordinal));
            Assert.Equal(shown ? ReleaseNotice.Page(newer!) : null, update?.Release is { } release ? ReleaseNotice.Page(release) : null);
        }

        Assert.Equal(shown ? UpdateLineKind.Released : UpdateLineKind.OffByChoice, line.Kind);
        Assert.All(Texts.Languages, language =>
        {
            var said = UpdateStatus.Say(line, Texts.Of(language), CultureInfo.GetCultureInfo(language), TimeZoneInfo.Utc);
            Assert.Equal(shown, said.Contains("0.9.5", StringComparison.Ordinal));
        });
    }

    private static ReleaseWatch Watch(FakeTimeProvider time, FakeGitHub github, string file, bool asks = true) =>
        new(new ReleaseAsk(ReleaseNotice.Latest, () => github, file, "0.9.4", () => asks), time, NullLogger.Instance);

    internal sealed class FakeGitHub(string answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Asked { get; } = [];

        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request);
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(answer, Encoding.UTF8, "application/json") });
        }
    }
}
