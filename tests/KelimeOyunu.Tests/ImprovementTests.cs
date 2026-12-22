using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using KelimeOyunu.Models;
using KelimeOyunu.Services;

namespace KelimeOyunu.Tests;

/// <summary>KEL-92: iyileştirme listesi, onayın dondurulması ve oyuncu mesajları.</summary>
[Collection("app")]
public class ImprovementTests(TestApp app)
{
    static async Task<int> CreateAsync(HttpClient admin, string title = "Karolar büyüsün", params int[] feedbackIds)
    {
        var r = await admin.PostAsJsonAsync("/api/admin/improvements", new { fields = new { title, plan = "1. büyüt", priority = "high", kind = "look" }, feedbackIds });
        r.EnsureSuccessStatusCode();
        var j = await r.ReadJson();
        Assert.Equal($"IY-{j.GetProperty("id").GetInt32()}", j.GetProperty("code").GetString());
        return j.GetProperty("id").GetInt32();
    }

    static Task<JsonElement> GetAsync(HttpClient admin, int id) => admin.GetFromJsonAsync<JsonElement>($"/api/admin/improvements/{id}");

    static async Task<HttpStatusCode> MoveAsync(HttpClient admin, int id, string status, string? until = null, string? version = null)
    {
        var hash = (await GetAsync(admin, id)).GetProperty("textHash").GetString();
        return (await admin.PostAsJsonAsync($"/api/admin/improvements/{id}/status", new { status, until, version, textHash = hash })).StatusCode;
    }

    static async Task<string?> StatusAsync(HttpClient admin, int id) => (await GetAsync(admin, id)).GetProperty("item").GetProperty("status").GetString();

    async Task<int> MessageAsync(HttpClient player, string text)
    {
        var r = await player.PostAsJsonAsync("/api/feedback", new { text });
        r.EnsureSuccessStatusCode();
        return int.Parse((await r.ReadJson()).GetProperty("code").GetString()![4..]);
    }

    [Fact]
    public async Task Improvement_goes_through_every_state_and_is_audited()
    {
        var admin = await app.AdminAsync();
        var id = await CreateAsync(admin);
        Assert.Equal(HttpStatusCode.BadRequest, await MoveAsync(admin, id, "in_progress"));   // onaysız başlanamaz
        Assert.Equal(HttpStatusCode.OK, await MoveAsync(admin, id, "approved"));
        Assert.Equal(HttpStatusCode.OK, await MoveAsync(admin, id, "in_progress"));
        Assert.Equal(HttpStatusCode.OK, await MoveAsync(admin, id, "awaiting_push"));
        Assert.Equal(HttpStatusCode.BadRequest, await MoveAsync(admin, id, "released"));      // sürüm zorunlu
        Assert.Equal(HttpStatusCode.OK, await MoveAsync(admin, id, "released", version: "1.1.18"));
        Assert.Equal("released", await StatusAsync(admin, id));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/admin/improvements/{id}", new { fields = new { plan = "başka" } })).StatusCode);
        Assert.True(app.WithDb(db => db.AdminAudits.Any(a => a.Action == "improvement.approved" && a.EntityId == id.ToString() && a.Admin == TestApp.AdminUser)));
    }

    [Fact]
    public async Task Changing_the_text_drops_the_approval_but_priority_and_notes_do_not()
    {
        var admin = await app.AdminAsync();
        var id = await CreateAsync(admin);
        await MoveAsync(admin, id, "approved");
        await MoveAsync(admin, id, "in_progress");
        async Task<bool> Put(object body) => (await (await admin.PutAsJsonAsync($"/api/admin/improvements/{id}", body)).ReadJson()).GetProperty("approvalDropped").GetBoolean();
        Assert.False(await Put(new { fields = new { priority = "urgent", jiraKey = "kel-92" }, addNote = "önce bu" }));
        Assert.Equal("in_progress", await StatusAsync(admin, id));
        Assert.True(await Put(new { fields = new { plan = "1. bambaşka bir iş" } }));
        var item = (await GetAsync(admin, id)).GetProperty("item");
        Assert.Equal("proposed", item.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("approvedHash").ValueKind);
        Assert.Equal("KEL-92", item.GetProperty("jiraKey").GetString());
        Assert.EndsWith(": önce bu", item.GetProperty("notes").GetString());
    }

    [Fact]
    public async Task Approval_only_counts_for_the_text_the_admin_saw()
    {
        var admin = await app.AdminAsync();
        var id = await CreateAsync(admin);
        var seen = await GetAsync(admin, id);
        (await admin.PutAsJsonAsync($"/api/admin/improvements/{id}", new { fields = new { risks = "sonradan eklendi" } })).EnsureSuccessStatusCode();
        var r = await admin.PostAsJsonAsync($"/api/admin/improvements/{id}/status", new { status = "approved", textHash = seen.GetProperty("textHash").GetString() });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync($"/api/admin/improvements/{id}/status", new { status = "approved" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"/api/admin/improvements/{id}", new { fields = new { title = "eski sayfa" }, rev = 0 })).StatusCode);
        Assert.Equal("proposed", await StatusAsync(admin, id));
    }

    [Fact]
    public async Task Deferred_needs_a_future_date_and_comes_back()
    {
        var admin = await app.AdminAsync();
        var id = await CreateAsync(admin);
        Assert.Equal(HttpStatusCode.BadRequest, await MoveAsync(admin, id, "deferred"));
        Assert.Equal(HttpStatusCode.BadRequest, await MoveAsync(admin, id, "deferred", "2020-01-01"));
        Assert.Equal(HttpStatusCode.OK, await MoveAsync(admin, id, "deferred", DateTime.UtcNow.AddDays(20).ToString("yyyy-MM-dd")));
        async Task<bool> Waiting() => (await admin.GetFromJsonAsync<JsonElement>("/api/admin/improvements")).GetProperty("items").EnumerateArray()
            .Single(x => x.GetProperty("id").GetInt32() == id).GetProperty("waiting").GetBoolean();
        Assert.False(await Waiting());
        await app.WithDbAsync(async db => { var x = db.Improvements.Single(i => i.Id == id); x.DeferUntil = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)); await db.SaveChangesAsync(); });
        Assert.True(await Waiting());
        Assert.Equal(HttpStatusCode.OK, await MoveAsync(admin, id, "rejected"));
        Assert.Equal(HttpStatusCode.BadRequest, await MoveAsync(admin, id, "approved"));      // önce yeniden değerlendirilir
    }

    [Theory]
    [InlineData("ab", null, null), InlineData("Geçerli", "çok acil", null), InlineData("Geçerli", null, "92")]
    public async Task Invalid_fields_are_rejected(string title, string? priority, string? jiraKey)
    {
        var admin = await app.AdminAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/admin/improvements", new { fields = new { title, priority, jiraKey } })).StatusCode);
    }

    [Fact]
    public async Task Messages_can_be_linked_searched_marked_and_deleted()
    {
        var admin = await app.AdminAsync();
        var (p1, _, _) = await app.PlayerAsync();
        var (p2, _, _) = await app.PlayerAsync();
        var tag = "Ş" + Random.Shared.Next(100000, 999999);
        int a = await MessageAsync(p1, $"{tag} harfler küçük"), b = await MessageAsync(p1, $"{tag} yine küçük"), c = await MessageAsync(p2, $"{tag} <img src=x>");
        var id = await CreateAsync(admin, "Mesajdan gelen", a, b);
        (await admin.PostAsJsonAsync($"/api/admin/feedback/{c}/link", new { improvementId = id })).EnsureSuccessStatusCode();
        var row = (await admin.GetFromJsonAsync<JsonElement>("/api/admin/improvements")).GetProperty("items").EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == id);
        Assert.Equal(3, row.GetProperty("messages").GetInt32());
        Assert.Equal(2, row.GetProperty("players").GetInt32());

        async Task<int> Count(string status) => (await admin.GetFromJsonAsync<JsonElement>($"/api/admin/feedback?status={status}&q={Uri.EscapeDataString(tag.ToLowerInvariant())}")).GetProperty("total").GetInt32();
        Assert.Equal(3, await Count("processed"));
        (await admin.PostAsJsonAsync($"/api/admin/feedback/{b}/status", new { status = "junk" })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/admin/feedback/{c}/link", new { improvementId = (int?)null })).EnsureSuccessStatusCode();
        Assert.Equal((1, 1, 1), (await Count("processed"), await Count("junk"), await Count("new")));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/admin/feedback/{c}/link", new { improvementId = 999999 })).StatusCode);

        (await admin.DeleteAsync($"/api/admin/feedback/{c}")).EnsureSuccessStatusCode();
        Assert.Equal(0, await Count("new"));
        Assert.False(app.WithDb(db => db.AdminAudits.Any(x => (x.Before + x.After).Contains(tag))));   // mesaj metni denetim kaydına sızmaz
    }

    [Fact]
    public async Task Players_and_strangers_cannot_reach_the_list_or_approve()
    {
        var admin = await app.AdminAsync();
        var id = await CreateAsync(admin);
        var (player, _, _) = await app.PlayerAsync();
        foreach (var (client, code) in new[] { (app.Anonymous(), HttpStatusCode.Unauthorized), (player, HttpStatusCode.Forbidden) })
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation("X-Admin-Request", "1");
            Assert.Equal(code, (await client.GetAsync("/api/admin/improvements")).StatusCode);
            Assert.Equal(code, (await client.GetAsync("/api/admin/feedback")).StatusCode);
            Assert.Equal(code, (await client.PostAsJsonAsync($"/api/admin/improvements/{id}/status", new { status = "approved" })).StatusCode);
        }
        Assert.Equal("proposed", await StatusAsync(admin, id));
    }
}
