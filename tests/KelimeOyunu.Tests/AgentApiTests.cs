using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace KelimeOyunu.Tests;

/// <summary>KEL-93: Claude'un anahtarı sadece izin verilen işleri yapabilir.</summary>
[Collection("app")]
public class AgentApiTests(TestApp app)
{
    const string Setting = "/api/admin/settings/agent.enabled";

    HttpClient Agent(string key = TestApp.AgentKey)
    {
        var c = app.Anonymous();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        c.DefaultRequestHeaders.Add("X-Admin-Request", "1");
        return c;
    }

    async Task<(HttpClient Agent, HttpClient Admin)> OpenAsync()
    {
        var admin = await app.AdminAsync();
        (await admin.PutAsJsonAsync(Setting, new { value = "1" })).EnsureSuccessStatusCode();
        return (Agent(), admin);
    }

    static async Task<JsonElement> ItemAsync(HttpClient agent, int id) =>
        (await agent.GetFromJsonAsync<JsonElement>($"/api/agent/improvements/{id}")).GetProperty("item");
    static async Task<int> RevAsync(HttpClient agent, int id) => (await ItemAsync(agent, id)).GetProperty("rev").GetInt32();
    static async Task<HttpStatusCode> MoveAsync(HttpClient agent, int id, string status, string? version = null) =>
        (await agent.PostAsJsonAsync($"/api/agent/improvements/{id}/status", new { status, version, rev = await RevAsync(agent, id) })).StatusCode;
    static async Task ApproveAsync(HttpClient admin, int id)
    {
        var hash = (await admin.GetFromJsonAsync<JsonElement>($"/api/admin/improvements/{id}")).GetProperty("textHash").GetString();
        (await admin.PostAsJsonAsync($"/api/admin/improvements/{id}/status", new { status = "approved", textHash = hash })).EnsureSuccessStatusCode();
    }
    static async Task<int> CreateAsync(HttpClient agent, params int[] feedbackIds)
    {
        var r = await agent.PostAsJsonAsync("/api/agent/improvements", new { fields = new { title = "Claude önerisi", plan = "1. yap" }, feedbackIds });
        r.EnsureSuccessStatusCode();
        return (await r.ReadJson()).GetProperty("id").GetInt32();
    }
    static async Task<int> MessageAsync(HttpClient player, string text) =>
        int.Parse((await (await player.PostAsJsonAsync("/api/feedback", new { text })).ReadJson()).GetProperty("code").GetString()![4..]);

    [Fact]
    public async Task Reads_messages_without_player_data_and_writes_a_proposal()
    {
        var (agent, _) = await OpenAsync();
        var name = "Gizli" + Random.Shared.Next(100000, 999999);
        var (player, playerId, _) = await app.PlayerAsync(name);
        var id = await MessageAsync(player, "harfler çok küçük");
        var raw = await agent.GetStringAsync("/api/agent/feedback");
        Assert.Contains("harfler çok küçük", raw);
        Assert.DoesNotContain(name, raw);
        Assert.DoesNotContain("player", raw, StringComparison.OrdinalIgnoreCase);

        var imp = await CreateAsync(agent, id);
        var detail = await agent.GetStringAsync($"/api/agent/improvements/{imp}");
        Assert.DoesNotContain(name, detail);
        Assert.DoesNotContain("playerId", detail);
        Assert.Equal(1, (await ItemAsync(agent, imp)).GetProperty("players").GetInt32());
        Assert.Equal("proposed", (await ItemAsync(agent, imp)).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await agent.PostAsync($"/api/agent/feedback/{id}/junk", null)).StatusCode);   // işlenmiş mesaj değişmez
        Assert.True(app.WithDb(db => db.AdminAudits.Any(a => a.Admin == "claude" && a.Action == "improvement.create" && a.EntityId == imp.ToString())));
        Assert.True(app.WithDb(db => db.AdminAudits.Any(a => a.Admin == "claude" && a.Action == "agent.read")));
        Assert.True(playerId > 0);
    }

    [Fact]
    public async Task Cannot_approve_defer_or_reject()
    {
        var (agent, admin) = await OpenAsync();
        var id = await CreateAsync(agent);
        foreach (var s in new[] { "approved", "deferred", "rejected", "proposed" }) Assert.Equal(HttpStatusCode.Forbidden, await MoveAsync(agent, id, s));
        Assert.Equal(HttpStatusCode.BadRequest, await MoveAsync(agent, id, "in_progress"));   // onay yok
        Assert.Equal(HttpStatusCode.BadRequest, await MoveAsync(agent, id, "released", "1.2.3"));

        await ApproveAsync(admin, id);
        Assert.True((await ItemAsync(agent, id)).GetProperty("approvalValid").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, await MoveAsync(agent, id, "in_progress"));
        Assert.Equal(HttpStatusCode.Forbidden, await MoveAsync(agent, id, "approved"));
        Assert.Equal(HttpStatusCode.OK, await MoveAsync(agent, id, "awaiting_push"));
        Assert.Equal(HttpStatusCode.OK, await MoveAsync(agent, id, "released", "1.2.3"));
    }

    [Fact]
    public async Task Cannot_change_approved_text_but_can_add_the_jira_key()
    {
        var (agent, admin) = await OpenAsync();
        var id = await CreateAsync(agent);
        async Task<HttpStatusCode> Put(object fields) => (await agent.PutAsJsonAsync($"/api/agent/improvements/{id}", new { fields, rev = await RevAsync(agent, id) })).StatusCode;
        Assert.Equal(HttpStatusCode.OK, await Put(new { plan = "1. daha iyi yap" }));
        Assert.Equal(HttpStatusCode.Conflict, (await agent.PutAsJsonAsync($"/api/agent/improvements/{id}", new { fields = new { plan = "x" } })).StatusCode);   // rev zorunlu
        await ApproveAsync(admin, id);
        Assert.Equal(HttpStatusCode.Conflict, await Put(new { plan = "gizlice başka iş" }));
        Assert.Equal(HttpStatusCode.Conflict, await Put(new { jiraKey = "KEL-1", priority = "urgent" }));
        Assert.Equal(HttpStatusCode.OK, await Put(new { jiraKey = "KEL-93" }));
        var item = await ItemAsync(agent, id);
        Assert.Equal("approved", item.GetProperty("status").GetString());
        Assert.True(item.GetProperty("approvalValid").GetBoolean());
    }

    [Fact]
    public async Task Key_opens_nothing_else()
    {
        var (agent, _) = await OpenAsync();
        foreach (var u in new[] { "players", "words", "settings", "audit", "improvements", "feedback", "summary" })
            Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync("/api/admin/" + u)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.PutAsJsonAsync(Setting, new { value = "1" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.DeleteAsync("/api/admin/feedback/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.GetAsync("/api/players/me")).StatusCode);
        Assert.Contains((await agent.DeleteAsync("/api/agent/feedback/1")).StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
    }

    [Fact]
    public async Task Wrong_key_is_401_and_switching_off_cuts_access()
    {
        var (agent, admin) = await OpenAsync();
        var (_, _, playerToken) = await app.PlayerAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Anonymous().GetAsync("/api/agent/feedback")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Agent("wfa_yanlis").GetAsync("/api/agent/feedback")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Agent(playerToken).GetAsync("/api/agent/feedback")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/agent/feedback")).StatusCode);   // admin oturumu da geçmez
        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync("/api/agent/feedback")).StatusCode);
        (await admin.PutAsJsonAsync(Setting, new { value = "0" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync("/api/agent/feedback")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.PostAsJsonAsync("/api/agent/improvements", new { fields = new { title = "olmaz" } })).StatusCode);
    }
}
