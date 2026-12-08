using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using cdeApi;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace cdeApiTest;

/// <summary>
/// Starts the real <c>Program</c> entry point in memory (<see cref="WebApplicationFactory{TEntryPoint}"/>) to check
/// the wiring: the route table, the token gate in front of it, CORS preflight and the startup catalog load. The
/// handshake token, the catalog folder and the settings stores are replaced, so the user's real
/// <c>%APPDATA%\cde</c> files are never touched. Not covered: Kestrel and the stdout handshake line.
/// </summary>
[TestFixture]
public class ProgramTests
{
    private const string Token = "test-token";

    private string _dir;
    private WebApplicationFactory<Program> _factory;

    [SetUp]
    public void SetUp()
    {
        _dir = Directory.CreateTempSubdirectory("cde-api-program-test").FullName;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.AddSingleton(new HandshakeToken(Token));
            s.AddSingleton(new ApiOptions { ConfigPath = _dir });
            s.AddSingleton(new UiStateStore(Path.Combine(_dir, "ui-state.json")));
            s.AddSingleton(new ColourRulesStore(Path.Combine(_dir, "colour-rules.txt")));
        }));
    }

    [TearDown]
    public void TearDown()
    {
        _factory.Dispose();
        try { Directory.Delete(_dir, true); }
        catch { /* best effort */ }
    }

    private HttpClient AuthorisedClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(TokenGate.HeaderName, Token);
        return client;
    }

    [Test]
    public void Every_route_is_mapped()
    {
        var routes = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(e => e.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods
                .Select(m => $"{m} {e.RoutePattern.RawText}"))
            .Order()
            .ToList();

        Assert.That(routes, Is.EqualTo(new[]
        {
            "GET /catalogs",
            "GET /colour-rules",
            "GET /colour-rules/defaults",
            "GET /entries/{ref}/children",
            "GET /entries/{ref}/path",
            "GET /entries/{ref}/treemap",
            "GET /health",
            "GET /jobs",
            "GET /jobs/events",
            "GET /shell/commands",
            "GET /ui-state",
            "DELETE /jobs/finished",
            "DELETE /jobs/{id:long}",
            "POST /catalogs/hash/preflight",
            "POST /catalogs/preflight",
            "POST /compare/summaries",
            "POST /jobs",
            "POST /jobs/{id:long}/cancel",
            "POST /search",
            "POST /session/reload",
            "POST /shell",
            "PUT /catalogs/{id:int}/description",
            "PUT /colour-rules",
            "PUT /ui-state",
        }.Order()));
    }

    [Test]
    public async Task Request_without_the_token_is_401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/health");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("unauthorized"));
    }

    [Test]
    public async Task Request_with_the_token_reaches_the_endpoint()
    {
        using var client = AuthorisedClient();

        var response = await client.GetAsync("/health");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("{\"status\":\"ok\"}"));
    }

    [Test]
    public async Task Bearer_token_reaches_the_endpoint()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);

        var response = await client.GetAsync("/health");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Cors_preflight_is_answered_without_the_token()
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/health");
        request.Headers.Add("Origin", "tauri://localhost");
        request.Headers.Add("Access-Control-Request-Method", "GET");

        var response = await client.SendAsync(request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That(response.Headers.GetValues("Access-Control-Allow-Origin"), Is.EqualTo(new[] { "*" }));
    }

    private static string WriteCatalogIn(string dir)
    {
        var data = Path.Combine(dir, "data");
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "a.txt"), "a");
        TestCatalog.WriteCatalog(data, Path.Combine(dir, "one.cdex"));
        return data;
    }

    private static async Task<CatalogsResponse> CatalogsAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<CatalogsResponse>("/catalogs", JsonSerializerOptions.Web))!;

    // The handshake must not wait on catalogs; the UI starts the load with /session/reload and shows its progress.
    [Test]
    public async Task Startup_does_not_load_catalogs()
    {
        WriteCatalogIn(_dir);
        using var client = AuthorisedClient();

        Assert.That((await CatalogsAsync(client)).CatalogsLoaded, Is.EqualTo(0));
    }

    [Test]
    public async Task Reload_without_a_path_loads_the_configured_folder()
    {
        var data = WriteCatalogIn(_dir);
        using var client = AuthorisedClient();

        var reload = await client.PostAsync("/session/reload", null);

        var done = TestCatalog.Events(await reload.Content.ReadAsStringAsync()).Last();
        Assert.That(done.Event, Is.EqualTo("done"));
        Assert.That(done.Data.GetProperty("catalogs").GetInt32(), Is.EqualTo(1));
        var catalogs = await CatalogsAsync(client);
        Assert.That(catalogs.CatalogsLoaded, Is.EqualTo(1));
        Assert.That(catalogs.Catalogs.Single().RootPath, Does.StartWith(data));
    }

    // The sidecar never reads a .cde (only cde-migrate does): /catalogs carries the file names for the UI notice.
    // The file is not a catalog at all, so a load that opened it would fail.
    [Test]
    public async Task Reload_lists_legacy_catalogs_by_name_without_opening_them()
    {
        var old = Path.Combine(_dir, "old.cde");
        File.WriteAllBytes(old, [0xC1, 0xFF, 0x00, 0x13]);
        using var client = AuthorisedClient();

        var reload = await client.PostAsync("/session/reload", null);

        Assert.That(TestCatalog.Events(await reload.Content.ReadAsStringAsync()).Last().Event, Is.EqualTo("done"));
        var catalogs = await CatalogsAsync(client);
        Assert.That(catalogs.CatalogsLoaded, Is.EqualTo(0));
        Assert.That(catalogs.LegacyCatalogs, Is.EqualTo(new[] { old }));
        Assert.That(catalogs.CatalogDir, Is.EqualTo(_dir));
    }

    [Test]
    public async Task Reload_loads_the_cdex_and_still_lists_a_legacy_file_beside_it()
    {
        WriteCatalogIn(_dir);
        var old = Path.Combine(_dir, "older.cde");
        File.WriteAllBytes(old, [1, 2, 3]);
        using var client = AuthorisedClient();

        await client.PostAsync("/session/reload", null);

        var catalogs = await CatalogsAsync(client);
        Assert.That(catalogs.CatalogsLoaded, Is.EqualTo(1));
        Assert.That(catalogs.LegacyCatalogs, Is.EqualTo(new[] { old }));
    }

    [Test]
    public async Task The_migrate_route_is_gone()
    {
        using var client = AuthorisedClient();

        var response = await client.PostAsync("/catalogs/migrate", null);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    // The sidecar's current directory is just wherever cde-tauri was launched, so it is not searched.
    [Test]
    public async Task Reload_does_not_search_the_current_directory()
    {
        var cwd = Directory.CreateTempSubdirectory("cde-api-program-cwd").FullName;
        var cwdBefore = Directory.GetCurrentDirectory();
        try
        {
            WriteCatalogIn(cwd);
            Directory.SetCurrentDirectory(cwd);
            using var client = AuthorisedClient();

            await client.PostAsync("/session/reload", null);

            Assert.That((await CatalogsAsync(client)).CatalogsLoaded, Is.EqualTo(0));
        }
        finally
        {
            Directory.SetCurrentDirectory(cwdBefore);
            Directory.Delete(cwd, recursive: true);
        }
    }

    [Test]
    public async Task A_rescan_job_submitted_over_http_runs_to_success()
    {
        WriteCatalogIn(_dir);
        using var client = AuthorisedClient();
        await client.PostAsync("/session/reload", null);

        var submit = await client.PostAsync("/jobs",
            new StringContent("{\"kind\":\"rescan\",\"catalogId\":0}", System.Text.Encoding.UTF8, "application/json"));

        Assert.That(submit.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        var job = JsonDocument.Parse(await submit.Content.ReadAsStringAsync()).RootElement;
        Assert.That(job.GetProperty("kind").GetString(), Is.EqualTo("rescan"));
        Assert.That(job.GetProperty("catalogName").GetString(), Is.EqualTo("one"));
        var id = job.GetProperty("id").GetInt64();

        JsonElement listed = default;
        for (var i = 0; i < 500; i++)
        {
            var list = JsonDocument.Parse(await client.GetStringAsync("/jobs")).RootElement;
            Assert.That(list.GetProperty("maxConcurrent").GetInt32(), Is.GreaterThan(0));
            listed = list.GetProperty("jobs").EnumerateArray().Single(j => j.GetProperty("id").GetInt64() == id);
            if (listed.GetProperty("state").GetString() is "succeeded" or "failed" or "cancelled") break;
            await Task.Delay(20);
        }

        Assert.That(listed.GetProperty("state").GetString(), Is.EqualTo("succeeded"));
        Assert.That(listed.GetProperty("result").GetProperty("entries").GetInt64(), Is.EqualTo(1));
        Assert.That((await client.DeleteAsync($"/jobs/{id}")).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
    }

    [Test]
    public async Task A_job_with_an_unknown_kind_is_400()
    {
        using var client = AuthorisedClient();

        var submit = await client.PostAsync("/jobs",
            new StringContent("{\"kind\":\"defrag\"}", System.Text.Encoding.UTF8, "application/json"));

        Assert.That(submit.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Settings_endpoints_use_the_registered_stores()
    {
        using var client = AuthorisedClient();

        var response = await client.PutAsync("/ui-state", new StringContent("{\"catalogColumnCount\":7}"));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(File.ReadAllText(Path.Combine(_dir, "ui-state.json")), Does.Contain("7"));
    }
}
