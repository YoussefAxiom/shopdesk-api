using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ShopDesk.Api.Data;

/// <summary>
/// Points Microsoft.Data.Sqlite at the operating system's libsqlite3 instead of the
/// bundled native binary. The bundled binary (SQLitePCLRaw.lib.e_sqlite3) carries
/// CVE-2025-6965 with no patched release, so the runtime image installs libsqlite3-0
/// and this initializer wires the provider to it. Runs once, before any connection
/// is opened, including in the test project that references this assembly.
/// </summary>
internal static class SqliteProvider
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        // Debian and Ubuntu install the runtime library as libsqlite3.so.0 and leave
        // the libsqlite3.so development symlink to libsqlite3-dev. The provider's
        // P/Invoke asks for "sqlite3", so resolve that name to the runtime library
        // instead of requiring a -dev package in production.
        NativeLibrary.SetDllImportResolver(
            typeof(SQLitePCL.SQLite3Provider_sqlite3).Assembly,
            (name, assembly, path) =>
                name == "sqlite3" && NativeLibrary.TryLoad("libsqlite3.so.0", assembly, path, out var handle)
                    ? handle
                    : IntPtr.Zero);

        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
    }
}
