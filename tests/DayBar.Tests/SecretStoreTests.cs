using DayBar.Services;

namespace DayBar.Tests;

/// <summary>
/// token 的静态保护。macOS 上 Protect/Forget 会动开发者的登录钥匙串
/// （service top.daybar.app.sync），可能覆盖/删掉正在使用的真实 token，
/// 所以涉及写入的用例在 macOS 上跳过；纯读（明文直通）不受影响。
/// </summary>
public sealed class SecretStoreTests
{
    /// <summary>
    /// Windows 上必须开着保护：DPAPI 按用户 + 应用熵，不占全局槽位，
    /// 没有「测试顶掉开发者真实 token」的问题；而下面几条用例要断言
    /// dpapi: 前缀与「密文不含明文」，保护一旦被全局关掉它们就会红
    /// （Windows CI 第一次跑就被这个坑绊倒过）。
    /// </summary>
    private static void AssertProtectionEnabled()
    {
        if (OperatingSystem.IsWindows())
            Assert.False(SecretStore.DisableProtection);
    }

    [Fact]
    public void Protect_Then_Unprotect_RoundTrips()
    {
        if (OperatingSystem.IsMacOS())
            return;
        AssertProtectionEnabled();
        const string plain = "tok_1234567890abcdef";

        var stored = SecretStore.Protect("sync.token", plain);

        Assert.Equal(plain, SecretStore.Unprotect("sync.token", stored));
        if (OperatingSystem.IsWindows())
        {
            Assert.StartsWith("dpapi:", stored);
            Assert.DoesNotContain(plain, stored);
            // 附加熵生效：换个键解不开。
            Assert.Equal("", SecretStore.Unprotect("sync.other", stored));
        }
    }

    [Fact]
    public void Unprotect_Passes_Through_Legacy_Plaintext()
    {
        Assert.False(SecretStore.IsProtected("legacy-token"));
        Assert.Equal("legacy-token", SecretStore.Unprotect("sync.token", "legacy-token"));
        Assert.Equal("", SecretStore.Unprotect("sync.token", ""));
        Assert.Equal("", SecretStore.Protect("sync.token", ""));
    }

    [Fact]
    public void LoadAccount_Migrates_Plaintext_Token_Out_Of_The_Database()
    {
        if (OperatingSystem.IsMacOS())
            return;
        AssertProtectionEnabled();
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        store.SaveSettings(new Dictionary<string, string>
        {
            ["sync.userId"] = "u1",
            ["sync.email"] = "a@b.c",
            ["sync.token"] = "plain-token",
            ["sync.expiresAt"] = "123",
        });
        var sync = new SyncStore(store);

        var account = sync.LoadAccount();

        Assert.NotNull(account);
        Assert.Equal("plain-token", account!.Token);
        Assert.Equal("a@b.c", account.Email);
        Assert.Equal(123, account.ExpiresAt);
        var stored = store.LoadSettings()["sync.token"];
        if (OperatingSystem.IsWindows())
        {
            Assert.True(SecretStore.IsProtected(stored));
            Assert.DoesNotContain("plain-token", stored);
        }
        // 迁移之后再读仍是同一个 token。
        Assert.Equal("plain-token", sync.LoadAccount()!.Token);
    }

    [Fact]
    public void SaveAccount_LoadAccount_ClearAccount_Keep_Token_Out_Of_The_Database()
    {
        if (OperatingSystem.IsMacOS())
            return;
        AssertProtectionEnabled();
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var sync = new SyncStore(store);

        sync.SaveAccount(new SyncAccount
        {
            UserId = "u1",
            Email = "a@b.c",
            DisplayName = "n",
            Token = "tok-abc",
            ExpiresAt = 42,
        });

        var loaded = sync.LoadAccount();
        Assert.NotNull(loaded);
        Assert.Equal("tok-abc", loaded!.Token);
        Assert.Equal("u1", loaded.UserId);
        Assert.Equal("n", loaded.DisplayName);
        Assert.Equal(42, loaded.ExpiresAt);
        if (OperatingSystem.IsWindows())
            Assert.DoesNotContain("tok-abc", store.LoadSettings()["sync.token"]);

        sync.ClearAccount();
        Assert.Null(sync.LoadAccount());
        Assert.Equal("", store.LoadSettings()["sync.token"]);
    }
}
