using System.IO;
using System.Runtime.InteropServices;

namespace ArxLens.Caching;

// Windows provides SQLite. Statements always bind values separately from SQL.
internal sealed partial class Sqlite : IDisposable
{
    private const string Lib = "winsqlite3.dll";
    private IntPtr db;

    public sealed class Failure(int code, string message) : Exception(message)
    {
        public bool Corrupt => (code & 255) is 11 or 26;
    }

    public Sqlite(string file)
    {
        try
        {
            Check(sqlite3_open16(file, out db));
            Check(sqlite3_busy_timeout(db, 1500));
        }
        catch { Dispose(); throw; }
    }

    private void Check(int rc)
    {
        if (rc != 0)
        {
            string errorMessage = "SQLite 打开失败";
            if (db != 0)
            {
                errorMessage = Marshal.PtrToStringUni(sqlite3_errmsg16(db)) ?? $"SQLite {rc}";
            }

            throw new Failure(rc, errorMessage);
        }
    }

    public void Execute(string sql, params object[] args) => Query(sql, null, args);

    public void Query(string sql, Action<string,byte[]>? read, params object[] args)
    {
        Check(sqlite3_prepare16_v2(db, sql, -1, out var stmt, 0));
        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                int n = i + 1;
                Check(args[i] switch
                {
                    string s => sqlite3_bind_text16(stmt, n, s, s.Length * 2, -1),
                    byte[] b => sqlite3_bind_blob(stmt, n, b, b.Length, -1),
                    _ => throw new ArgumentException("Unsupported SQLite parameter")
                });
            }
            int rc;
            while ((rc = sqlite3_step(stmt)) == 100)
            {
                if (read == null) continue;
                string key = Marshal.PtrToStringUni(sqlite3_column_text16(stmt, 0)) ?? "";
                byte[] data = [];
                if (sqlite3_column_count(stmt) > 1)
                {
                    int length = sqlite3_column_bytes(stmt, 1);
                    if (length > 128 * 1024 * 1024) throw new InvalidDataException();
                    data = new byte[length];
                    if (length != 0) Marshal.Copy(sqlite3_column_blob(stmt, 1), data, 0, length);
                }
                read(key, data);
            }
            if (rc != 101) Check(rc);
        }
        finally { sqlite3_finalize(stmt); }
    }

    public void Dispose()
    {
        if (db != 0) sqlite3_close(db);
        db = 0;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf16)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static partial int sqlite3_open16(string path, out nint db);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf16)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static partial int sqlite3_prepare16_v2(nint db,string sql,int size,out nint stmt,nint tail);


    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf16)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static partial int sqlite3_bind_text16(nint stmt,int index,string text,int bytes,nint destructor);


    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static partial int sqlite3_bind_blob(nint stmt,int index,[In] byte[] data,int size,nint destructor);


    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static partial int sqlite3_busy_timeout(nint db,int ms);


    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static partial nint sqlite3_errmsg16(nint db);


    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static partial int sqlite3_step(nint stmt);


    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static partial nint sqlite3_column_text16(nint stmt,int index);


    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static partial int sqlite3_column_count(nint stmt);


    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static partial int sqlite3_column_bytes(nint stmt,int index);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static partial nint sqlite3_column_blob(nint stmt,int index);


    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static partial int sqlite3_finalize(nint stmt);


    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static partial int sqlite3_close(nint db);
}

