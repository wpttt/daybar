using System.Runtime.CompilerServices;
using DayBar.Services;

namespace DayBar.Tests;

/// <summary>
/// 测试工程的全局初始化。
///
/// 关掉 token 的静态保护（钥匙串 / DPAPI）：
///   · macOS 的钥匙串项是**全局**的（service + account 固定），测试并行跑时
///     互相覆盖同一个槽位，「数据目录迁移」那条用例读到的不是自己写的 token；
///   · 更要命的是测试写的就是 App 真正在用的那个槽位——跑一次 dotnet test
///     就把 App 的登录 token 顶掉，表现为设置页突然「登录已过期」，
///     而数据好好地躺在云端。
///
/// 所以测试一律明文落库：既不碰开发者的钥匙串，也不互相串扰。
/// </summary>
internal static class TestSetup
{
    [ModuleInitializer]
    internal static void Init()
    {
        SecretStore.DisableProtection = true;
    }
}
