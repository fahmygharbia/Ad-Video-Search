using AdVideoSearch.Domain.Billing;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdVideoSearch.Application.Billing;
using AdVideoSearch.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace AdVideoSearch.Tests.Integration.Accounts;

/// <summary>
/// The paid model end to end, over HTTP and against Postgres: an administrator defines a plan, an
/// account is put on it, and what the quota gate enforces follows. These are the interactions the
/// milestone exists for, so each test drives the whole chain rather than a piece of it.
/// </summary>
public sealed class PlanAdminTests
{
    [Fact]
    public async Task A_plan_an_administrator_defines_is_what_the_quota_gate_enforces()
    {
        var (factory, admin, member) = await SetUpAsync();

        using (var created = await CreatePlanAsync(admin, "starter", new { searchesPerHour = 2, searchesPerDay = 5, downloadsPerDay = 3 }))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        using (var assigned = await AssignAsync(admin, member, "starter", periodEnd: factory.Clock.GetUtcNow().AddMonths(1)))
        {
            Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        }

        // The meter is the server's own answer, and it names the plan it came from.
        using var usage = await member.Http.GetAsync("/api/accounts/usage", TestContext.Current.CancellationToken);
        using var meter = JsonDocument.Parse(await usage.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        Assert.Equal("starter", meter.RootElement.GetProperty("planCode").GetString());
        Assert.Equal(2, meter.RootElement.GetProperty("searchesPerHour").GetInt32());
        Assert.Equal(5, meter.RootElement.GetProperty("searchesPerDay").GetInt32());
        Assert.Equal(3, meter.RootElement.GetProperty("downloadsPerDay").GetInt32());

        // Two searches fit the plan, the third does not: the gate reads the plan, not a setting.
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            using var allowed = await member.SearchAsync();

            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var refused = await member.SearchAsync();

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);

        var problem = await Problem(refused);

        Assert.Equal("quota.searches_per_hour", problem.GetProperty("code").GetString());
        Assert.Equal(2, problem.GetProperty("values").GetProperty("cap").GetInt32());
    }

    [Fact]
    public async Task Editing_the_plan_changes_the_gate_on_the_very_next_request()
    {
        var (factory, admin, member) = await SetUpAsync();

        var planId = await CreatePlanIdAsync(admin, "starter", new { searchesPerHour = 1, searchesPerDay = 5, downloadsPerDay = 3 });

        using (var assigned = await AssignAsync(admin, member, "starter", factory.Clock.GetUtcNow().AddMonths(1)))
        {
            Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        }

        using (var first = await member.SearchAsync())
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        }

        using (var refused = await member.SearchAsync())
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        }

        // The administrator raises the plan's hourly allowance. Nothing is restarted and nothing is
        // cached, so the account's next search is measured against the new number.
        using (var edited = await admin.Http.PutAsJsonAsync(
            $"/api/admin/plans/{planId:D}",
            new { quotas = new { searchesPerHour = 3 } },
            TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, edited.StatusCode);

            using var body = JsonDocument.Parse(await edited.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

            Assert.Equal(3, body.RootElement.GetProperty("quotas").GetProperty("searchesPerHour").GetInt32());
        }

        using var allowed = await member.SearchAsync();

        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    [Fact]
    public async Task A_lapsed_subscription_falls_back_to_the_free_plan_and_the_lapse_is_recorded()
    {
        var (factory, admin, member) = await SetUpAsync();

        await CreatePlanAsync(admin, "starter", new { searchesPerHour = 1, searchesPerDay = 2, downloadsPerDay = 1 });

        using (var assigned = await AssignAsync(admin, member, "starter", factory.Clock.GetUtcNow().AddDays(1)))
        {
            Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        }

        var onPlan = await Meter(member);
        {
            Assert.Equal("starter", onPlan.GetProperty("planCode").GetString());
            Assert.Equal(1, onPlan.GetProperty("searchesPerHour").GetInt32());
        }

        // A day and a minute later the period has run out. The account is not refused: it is held to
        // the free plan, which is the fallback the design names.
        factory.Clock.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(1));

        var afterLapse = await Meter(member);
        {
            Assert.Equal("free", afterLapse.GetProperty("planCode").GetString());
            Assert.Equal(20, afterLapse.GetProperty("searchesPerHour").GetInt32());
        }

        using var subscription = await member.Http.GetAsync("/api/accounts/subscription", TestContext.Current.CancellationToken);
        var subscriptionText = await subscription.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.True(subscription.IsSuccessStatusCode, subscriptionText);

        using var subscriptionBody = JsonDocument.Parse(subscriptionText);

        Assert.Equal("free", subscriptionBody.RootElement.GetProperty("plan").GetProperty("code").GetString());
        Assert.Equal("Lapsed", subscriptionBody.RootElement.GetProperty("subscription").GetProperty("status").GetString());
        Assert.True(subscriptionBody.RootElement.GetProperty("subscription").GetProperty("isFallback").GetBoolean());

        // The lapse is a fact in the ledger, recorded by the system rather than by a person.
        using var detail = await admin.Http.GetAsync($"/api/admin/accounts/{member.Id:D}", TestContext.Current.CancellationToken);
        using var detailBody = JsonDocument.Parse(await detail.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var events = detailBody.RootElement.GetProperty("events").EnumerateArray().ToArray();

        Assert.Contains(events, fact => fact.GetProperty("kind").GetString() == "Lapsed");
        Assert.Contains(events, fact => fact.GetProperty("source").GetString() == "Admin" && fact.GetProperty("kind").GetString() == "PlanChanged");
    }

    [Fact]
    public async Task A_cancelled_subscription_falls_back_to_the_free_plan_at_once()
    {
        var (factory, admin, member) = await SetUpAsync();

        await CreatePlanAsync(admin, "starter", new { searchesPerHour = 2, searchesPerDay = 5, downloadsPerDay = 3 });

        using (var assigned = await AssignAsync(admin, member, "starter", factory.Clock.GetUtcNow().AddMonths(1)))
        {
            Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        }

        using (var cancelled = await admin.Http.PostAsJsonAsync(
            $"/api/admin/accounts/{member.Id:D}/plan/cancel",
            new { note = "Refunded" },
            TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);

            using var body = JsonDocument.Parse(await cancelled.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

            Assert.Equal("Cancelled", body.RootElement.GetProperty("status").GetString());
        }

        var meter = await Meter(member);

        Assert.Equal("free", meter.GetProperty("planCode").GetString());
        Assert.Equal(20, meter.GetProperty("searchesPerHour").GetInt32());

        using var detail = await admin.Http.GetAsync($"/api/admin/accounts/{member.Id:D}", TestContext.Current.CancellationToken);
        using var detailBody = JsonDocument.Parse(await detail.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var cancelledFact = detailBody.RootElement.GetProperty("events").EnumerateArray()
            .First(fact => fact.GetProperty("kind").GetString() == "Cancelled");

        Assert.Equal(admin.Account.Email, cancelledFact.GetProperty("actorEmail").GetString());
        Assert.Equal("Refunded", cancelledFact.GetProperty("note").GetString());
    }

    [Fact]
    public async Task A_member_is_refused_every_admin_plan_route()
    {
        var (factory, admin, member) = await SetUpAsync();

        var planId = await CreatePlanIdAsync(admin, "starter", new { searchesPerHour = 2, searchesPerDay = 5, downloadsPerDay = 3 });

        var attempts = new (HttpMethod Method, string Route)[]
        {
            (HttpMethod.Get, "/api/admin/plans"),
            (HttpMethod.Post, "/api/admin/plans"),
            (HttpMethod.Get, $"/api/admin/plans/{planId:D}"),
            (HttpMethod.Put, $"/api/admin/plans/{planId:D}"),
            (HttpMethod.Get, $"/api/admin/plans/{planId:D}/events"),
            (HttpMethod.Get, "/api/admin/accounts/overview"),
            (HttpMethod.Get, $"/api/admin/accounts/{member.Id:D}"),
            (HttpMethod.Post, $"/api/admin/accounts/{member.Id:D}/plan"),
        };

        foreach (var (method, route) in attempts)
        {
            using var request = new HttpRequestMessage(method, route)
            {
                Content = method == HttpMethod.Get ? null : JsonContent.Create(new { code = "hacked", planCode = "free" }),
            };

            using var response = await member.Http.SendAsync(request, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

            Assert.Equal("account.forbidden", problem.RootElement.GetProperty("code").GetString());
        }

        // Nothing the member sent changed the catalogue.
        using var plans = await admin.Http.GetAsync("/api/admin/plans", TestContext.Current.CancellationToken);
        using var plansBody = JsonDocument.Parse(await plans.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        Assert.DoesNotContain(
            plansBody.RootElement.EnumerateArray(),
            plan => plan.GetProperty("code").GetString() == "hacked");
    }

    [Fact]
    public async Task A_plan_is_named_and_described_in_each_language_the_product_ships_in()
    {
        var (factory, admin, member) = await SetUpAsync();

        using (var created = await admin.Http.PostAsJsonAsync(
            "/api/admin/plans",
            new
            {
                code = "pro",
                price = 29,
                currency = "USD",
                interval = "Month",
                quotas = new { searchesPerHour = 60, searchesPerDay = 120, downloadsPerDay = 90 },
                translations = new object[]
                {
                    new { language = "en", name = "Pro", description = "Sixty searches an hour." },
                    new { language = "ar", name = "الاحترافية", description = "ستون بحثًا في الساعة." },
                    new { language = "es", name = "Pro", description = "Sesenta búsquedas por hora." },
                },
            },
            TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        using (var assigned = await AssignAsync(admin, member, "pro", factory.Clock.GetUtcNow().AddMonths(1)))
        {
            Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        }

        var arabic = await InLanguage(member.Http, "/api/accounts/subscription", "ar-EG");
        {
            var plan = arabic.GetProperty("plan");

            Assert.Equal("الاحترافية", plan.GetProperty("name").GetString());
            Assert.Equal("ar", plan.GetProperty("language").GetString());
            Assert.Equal(0, plan.GetProperty("missingLanguages").GetArrayLength());
        }

        var spanish = await InLanguage(member.Http, "/api/accounts/subscription", "es");
        {
            Assert.Equal("Sesenta búsquedas por hora.", spanish.GetProperty("plan").GetProperty("description").GetString());
        }

        var fallback = await InLanguage(member.Http, "/api/accounts/subscription", "fr");
        {
            // A language the product does not ship in gets the default text rather than nothing.
            Assert.Equal("en", fallback.GetProperty("plan").GetProperty("language").GetString());
        }

        // A plan that is missing a supported language says so, instead of showing a blank name.
        using (var partial = await admin.Http.PostAsJsonAsync(
            "/api/admin/plans",
            new
            {
                code = "partial",
                price = 5,
                currency = "USD",
                interval = "Year",
                quotas = new { searchesPerHour = 5, searchesPerDay = 5, downloadsPerDay = 5 },
                translations = new object[] { new { language = "en", name = "Partial", description = string.Empty } },
            },
            TestContext.Current.CancellationToken))
        {
            using var body = JsonDocument.Parse(await partial.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            var missing = body.RootElement.GetProperty("missingLanguages").EnumerateArray().Select(language => language.GetString()).ToArray();

            Assert.Equal("ar,es", string.Join(",", missing));
        }
    }

    [Fact]
    public async Task A_plan_code_is_unique_immutable_and_the_free_plan_stays_free()
    {
        var (factory, admin, member) = await SetUpAsync();

        var planId = await CreatePlanIdAsync(admin, "starter", new { searchesPerHour = 2, searchesPerDay = 5, downloadsPerDay = 3 });

        using (var duplicate = await CreatePlanAsync(admin, "starter", new { searchesPerHour = 9, searchesPerDay = 9, downloadsPerDay = 9 }))
        {
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
            Assert.Equal("plan.code_taken", (await Problem(duplicate)).GetProperty("code").GetString());
        }

        using (var moved = await admin.Http.PutAsJsonAsync(
            $"/api/admin/plans/{planId:D}",
            new { code = "renamed" },
            TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.Conflict, moved.StatusCode);
            Assert.Equal("plan.code_immutable", (await Problem(moved)).GetProperty("code").GetString());
        }

        using var plans = await admin.Http.GetAsync("/api/admin/plans", TestContext.Current.CancellationToken);
        using var plansBody = JsonDocument.Parse(await plans.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var free = plansBody.RootElement.EnumerateArray().First(plan => plan.GetProperty("code").GetString() == "free");

        using (var deactivated = await admin.Http.PutAsJsonAsync(
            $"/api/admin/plans/{free.GetProperty("id").GetGuid():D}",
            new { isActive = false },
            TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.Conflict, deactivated.StatusCode);
            Assert.Equal("plan.free_plan_required", (await Problem(deactivated)).GetProperty("code").GetString());
        }

        using (var priced = await admin.Http.PutAsJsonAsync(
            $"/api/admin/plans/{free.GetProperty("id").GetGuid():D}",
            new { price = 5 },
            TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.Conflict, priced.StatusCode);
            Assert.Equal("plan.free_plan_price", (await Problem(priced)).GetProperty("code").GetString());
        }

        // The free plan's counters can still be edited, and the edit reaches the gate.
        using (var edited = await admin.Http.PutAsJsonAsync(
            $"/api/admin/plans/{free.GetProperty("id").GetGuid():D}",
            new { quotas = new { searchesPerHour = 7 } },
            TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        }

        var meter = await Meter(member);

        Assert.Equal(7, meter.GetProperty("searchesPerHour").GetInt32());
        Assert.Equal("free", meter.GetProperty("planCode").GetString());
    }

    [Fact]
    public async Task Every_plan_change_is_recorded_with_who_made_it_and_what_moved()
    {
        var (factory, admin, member) = await SetUpAsync();

        var planId = await CreatePlanIdAsync(admin, "starter", new { searchesPerHour = 2, searchesPerDay = 5, downloadsPerDay = 3 });

        using (var edited = await admin.Http.PutAsJsonAsync(
            $"/api/admin/plans/{planId:D}",
            new { price = 12, quotas = new { searchesPerHour = 4 } },
            TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        }

        using var response = await admin.Http.GetAsync($"/api/admin/plans/{planId:D}/events", TestContext.Current.CancellationToken);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var events = body.RootElement.EnumerateArray().ToArray();

        Assert.Equal(2, events.Length);
        Assert.Equal("Updated", events[0].GetProperty("kind").GetString());
        Assert.Equal(admin.Account.Email, events[0].GetProperty("actorEmail").GetString());
        Assert.Equal("2 -> 4", events[0].GetProperty("changes").GetProperty("searchesPerHour").GetString());
        Assert.Equal("Created", events[1].GetProperty("kind").GetString());
    }

    [Fact]
    public async Task A_payment_provider_reports_a_change_into_the_same_ledger()
    {
        var (factory, admin, member) = await SetUpAsync();

        await CreatePlanAsync(admin, "pro", new { searchesPerHour = 40, searchesPerDay = 80, downloadsPerDay = 60 });

        // Nothing integrates a provider. This is the seam: a provider's report is applied by the
        // same code an administrator's change goes through, and it lands in the same history.
        using var scope = factory.Services.CreateScope();
        var sink = scope.ServiceProvider.GetRequiredService<ISubscriptionChangeSink>();

        var applied = await sink.ApplyAsync(
            new ProviderSubscriptionChange(
                member.Id,
                "pro",
                SubscriptionStatus.Active,
                factory.Clock.GetUtcNow(),
                factory.Clock.GetUtcNow().AddMonths(1),
                "sub_12345",
                "Paid by card"),
            TestContext.Current.CancellationToken);

        Assert.Null(applied.Refusal);
        Assert.Equal("pro", applied.Subscription!.PlanCode);

        var meter = await Meter(member);

        Assert.Equal("pro", meter.GetProperty("planCode").GetString());
        Assert.Equal(40, meter.GetProperty("searchesPerHour").GetInt32());

        using var detail = await admin.Http.GetAsync($"/api/admin/accounts/{member.Id:D}", TestContext.Current.CancellationToken);
        using var detailBody = JsonDocument.Parse(await detail.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var fact = detailBody.RootElement.GetProperty("events").EnumerateArray()
            .First(record => record.GetProperty("kind").GetString() == "PlanChanged");

        Assert.Equal("PaymentProvider", fact.GetProperty("source").GetString());
        Assert.Equal("sub_12345", fact.GetProperty("externalReference").GetString());
        Assert.Equal("pro", fact.GetProperty("toPlanCode").GetString());
    }

    [Fact]
    public async Task A_new_account_starts_on_the_free_plan_and_the_admin_list_shows_it()
    {
        var (factory, admin, member) = await SetUpAsync();

        using (var subscription = await member.Http.GetAsync("/api/accounts/subscription", TestContext.Current.CancellationToken))
        {
            using var body = JsonDocument.Parse(await subscription.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

            Assert.Equal("free", body.RootElement.GetProperty("plan").GetProperty("code").GetString());
            Assert.Equal("Active", body.RootElement.GetProperty("subscription").GetProperty("status").GetString());
            Assert.False(body.RootElement.GetProperty("subscription").GetProperty("isFallback").GetBoolean());
        }

        using var response = await admin.Http.GetAsync("/api/admin/accounts/overview", TestContext.Current.CancellationToken);
        using var overview = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var row = overview.RootElement.EnumerateArray().First(account => account.GetProperty("account").GetProperty("id").GetGuid() == member.Id);

        Assert.Equal("free", row.GetProperty("plan").GetProperty("code").GetString());
        Assert.Equal("Active", row.GetProperty("subscription").GetProperty("status").GetString());
        Assert.Equal(20, row.GetProperty("usage").GetProperty("searchesPerHour").GetInt32());
        Assert.Equal(0, row.GetProperty("usage").GetProperty("searchesThisHour").GetInt32());
    }

    [Fact]
    public async Task A_stranger_and_a_suspended_account_get_a_problem_document_with_a_code()
    {
        var (factory, admin, member) = await SetUpAsync();

        using (var anonymous = await AccountClient.Anonymous(factory).GetAsync("/api/accounts/me", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

            var problem = await Problem(anonymous);

            Assert.Equal("auth.not_signed_in", problem.GetProperty("code").GetString());
            Assert.True(problem.TryGetProperty("values", out _));
            Assert.True(problem.TryGetProperty("traceId", out _));
        }

        using (var suspended = await admin.Http.PostAsync($"/api/admin/accounts/{member.Id:D}/suspend", content: null, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, suspended.StatusCode);
        }

        using (var refused = await member.Http.GetAsync("/api/accounts/subscription", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal("account.suspended", (await Problem(refused)).GetProperty("code").GetString());
        }
    }

    // ---- the harness ---------------------------------------------------------------------------

    private static async Task<(AccountsApiFactory Factory, AccountClient Admin, AccountClient Member)> SetUpAsync()
    {
        var administrator = $"admin-{Guid.NewGuid():N}@advideosearch.test";
        var factory = new AccountsApiFactory(new AccountsApiOptions(AdministratorEmail: administrator));
        var admin = await AccountClient.RegisterAsync(factory, email: administrator);
        var member = await AccountClient.RegisterAsync(factory);

        return (factory, admin, member);
    }

    private static async Task<HttpResponseMessage> CreatePlanAsync(AccountClient admin, string code, object quotas)
    {
        var response = await admin.Http.PostAsJsonAsync("/api/admin/plans", PlanBody(code, quotas), TestContext.Current.CancellationToken);

        return response;
    }

    private static async Task<Guid> CreatePlanIdAsync(AccountClient admin, string code, object quotas)
    {
        using var response = await admin.Http.PostAsJsonAsync("/api/admin/plans", PlanBody(code, quotas), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static object PlanBody(string code, object quotas) => new
    {
        code,
        price = 19,
        currency = "USD",
        interval = "Month",
        quotas,
        translations = new object[] { new { language = "en", name = code, description = $"{code} plan" } },
    };

    private static Task<HttpResponseMessage> AssignAsync(AccountClient admin, AccountClient member, string planCode, DateTimeOffset periodEnd) =>
        admin.Http.PostAsJsonAsync(
            $"/api/admin/accounts/{member.Id:D}/plan",
            new { planCode, periodStart = (DateTimeOffset?)null, periodEnd, note = "Assigned by an administrator" },
            TestContext.Current.CancellationToken);

    private static async Task<JsonElement> Meter(AccountClient member)
    {
        using var response = await member.Http.GetAsync("/api/accounts/usage", TestContext.Current.CancellationToken);

        response.EnsureSuccessStatusCode();

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        return body.RootElement.Clone();
    }

    private static async Task<JsonElement> Problem(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        return body.RootElement.Clone();
    }

    private static async Task<JsonElement> InLanguage(HttpClient http, string route, string language)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, route);
        request.Headers.Add("Accept-Language", language);

        using var response = await http.SendAsync(request, TestContext.Current.CancellationToken);

        response.EnsureSuccessStatusCode();

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        return body.RootElement.Clone();
    }
}
