using System.Runtime.CompilerServices;
using DayBar.Services;

namespace DayBar.Tests;

/// <summary>
/// 测试工程的全局初始化。
///
/// 只在 **macOS** 上关掉 token 的静态保护（钥匙串）：
///   · macOS 的钥匙串项是**全局**的（service + account 固定），测试并行跑时
///     互相覆盖同一个槽位，「数据目录迁移」那条用例读到的不是自己写的 token；
///   · 更要命的是测试写的就是 App 真正在用的那个槽位——跑一次 dotnet test
///     就把 App 的登录 token 顶掉了，表现为设置页突然「登录已过期」，
///     而数据好好地躺在云端。
///
/// 所以 macOS 上测试一律明文落库：既不碰开发者的钥匙串，也不互相串扰。
///
/// **Windows 上不能关**：DPAPI 是按用户 + 应用熵的，不占全局槽位，没有污染问题；
/// 而且 SecretStoreTests 那几条用例要断言 dpapi: 前缀与「密文不含明文」，
/// 保护一旦被关掉它们就会红（这条教训是 Windows CI 第一次跑出来的）。
/// </summary>
internal static class TestSetup
{
    [ModuleInitializer]
    internal static void Init()
    {
        if (OperatingSystem.IsMacOS())
            SecretStore.DisableProtection = true;
    }
}
