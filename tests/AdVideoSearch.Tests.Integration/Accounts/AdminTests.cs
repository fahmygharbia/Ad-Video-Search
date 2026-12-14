using System.Net;
using System.Net.Http.Json;

namespace AdVideoSearch.Tests.Integration.Accounts;

/// <summary>
/// The administrator surface (design 13, M6 "admin suspend"): the one action that stops an account
/// consuming the product's allowance, and the refusals that keep the surface small.
/// </summary>
public sealed class AdminTests
{
    [Fact]
    public async Task Suspending_an_account_refuses_it_everywhere_and_activating_restores_it()
    {
        var administrator = $"admin-{Guid.NewGuid():N}@advideosearch.test";

        using var factory = new AccountsApiFactory(new AccountsApiOptions(AdministratorEmail: administrator));
        var admin = await AccountClient.RegisterAsync(factory, email: administrator);

        Assert.Equal("Admin", admin.Account.Role);

        var member = await AccountClient.RegisterAsync(factory);

        using (var search = await member.SearchAsync())
        {
            Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        }

        using (var suspended = await admin.Http.PostAsync($"/api/admin/accounts/{member.Id:D}/suspend", content: null, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, suspended.StatusCode);
        }

        using (var me = await member.Http.GetAsync("/api/accounts/me", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, me.StatusCode);
            Assert.Contains("suspended", await me.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        }

        using (var search = await member.SearchAsync())
        {
            Assert.Equal(HttpStatusCode.Forbidden, search.StatusCode);
        }

        using (var signIn = await AccountClient.Anonymous(factory).PostAsJsonAsync(
            "/api/accounts/sign-in",
            new { email = member.Account.Email, password = member.Password },
            TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, signIn.StatusCode);
            Assert.Contains("suspended", await signIn.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        }

        using (var activated = await admin.Http.PostAsync($"/api/admin/accounts/{member.Id:D}/activate", content: null, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, activated.StatusCode);
        }

        using var after = await member.SearchAsync();

        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
    }

    [Fact]
    public async Task An_administrator_cannot_suspend_their_own_account()
    {
        var administrator = $"admin-{Guid.NewGuid():N}@advideosearch.test";

        using var factory = new AccountsApiFactory(new AccountsApiOptions(AdministratorEmail: administrator));
        var admin = await AccountClient.RegisterAsync(factory, email: administrator);

        using var response = await admin.Http.PostAsync($"/api/admin/accounts/{admin.Id:D}/suspend", content: null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("cannot suspend your own account", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);

        using var me = await admin.Http.GetAsync("/api/accounts/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Fact]
    public async Task A_member_cannot_reach_the_admin_routes()
    {
        using var factory = new AccountsApiFactory(new AccountsApiOptions());
        var member = await AccountClient.RegisterAsync(factory);

        using var list = await member.Http.GetAsync("/api/admin/accounts", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);

        using var suspend = await member.Http.PostAsync($"/api/admin/accounts/{member.Id:D}/suspend", content: null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, suspend.StatusCode);
    }

    [Fact]
    public async Task Suspending_an_account_that_does_not_exist_is_a_404()
    {
        var administrator = $"admin-{Guid.NewGuid():N}@advideosearch.test";

        using var factory = new AccountsApiFactory(new AccountsApiOptions(AdministratorEmail: administrator));
        var admin = await AccountClient.RegisterAsync(factory, email: administrator);

        using var response = await admin.Http.PostAsync($"/api/admin/accounts/{Guid.NewGuid():D}/suspend", content: null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task The_account_list_names_every_account_and_its_status()
    {
        var administrator = $"admin-{Guid.NewGuid():N}@advideosearch.test";

        using var factory = new AccountsApiFactory(new AccountsApiOptions(AdministratorEmail: administrator));
        var admin = await AccountClient.RegisterAsync(factory, email: administrator);
        var member = await AccountClient.RegisterAsync(factory);

        using var response = await admin.Http.GetAsync("/api/admin/accounts", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var listed = await response.Content.ReadFromJsonAsync<AdVideoSearch.Api.Accounts.AccountDto[]>(TestContext.Current.CancellationToken);

        Assert.NotNull(listed);
        Assert.Contains(listed, account => account.Id == admin.Id && account.Role == "Admin");
        Assert.Contains(listed, account => account.Id == member.Id && account.Status == "Active");
    }
}
