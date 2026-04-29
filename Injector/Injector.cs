// =============================================================================
// Injector.cs  ─  osu! プロセスを自動検出して DLL をインジェクトする
//
// ManagedInjector.exe は不要。
// HoLLy.ManagedInjector NuGet パッケージを直接使用する。
// x86 でビルドすることで 32bit の osu! にインジェクト可能。
//
// ■ ビルド方法
//   dotnet build Injector\Injector.csproj -c Release -r win-x86
//
// ■ 使い方
//   1. osu! を -devserver で起動する
//   2. Injector.exe をダブルクリック (管理者権限推奨)
// =============================================================================

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using HoLLy.ManagedInjector;

namespace OsuRelaxInjector
{
    internal static class Program
    {
        private const string PatcherDll  = "OsuRelaxPatcher.dll";
        private const string TypeName    = "OsuRelaxPatcher.Program";
        private const string MethodName  = "Initialize";

        static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            Console.Title = "osu! Relax Patcher Injector";

            Log("===========================================");
            Log("  osu! Relax Patcher  ─  自動インジェクター");
            Log("===========================================");

            // ------------------------------------------------------------------
            // 1. OsuRelaxPatcher.dll の存在確認
            // ------------------------------------------------------------------
            var dllPath = ResolveDllPath();
            if (dllPath == null)
            {
                Error($"'{PatcherDll}' が見つかりません。");
                Error("Injector.exe と同じフォルダに置いてください。");
                return Fail();
            }
            Log($"DLL: {dllPath}");

            // ------------------------------------------------------------------
            // 2. osu! プロセスを自動検出 (最大30秒待機)
            // ------------------------------------------------------------------
            var osuProc = WaitForOsuProcess(timeoutSeconds: 30);
            if (osuProc == null)
            {
                Error("osu! プロセスが見つかりませんでした。");
                Error("osu! を起動してから再実行してください。");
                return Fail();
            }
            Log($"osu! 検出: PID={osuProc.Id}  ({osuProc.MainWindowTitle})");

            // ------------------------------------------------------------------
            // 3. インジェクト
            // ------------------------------------------------------------------
            Log("インジェクト中...");
            try
            {
                var process = new InjectableProcess((uint)osuProc.Id);

                var status = process.GetStatus();
                Log($"プロセス状態: {status}");
                if (status != ProcessStatus.Ok)
                {
                    Error($"インジェクト不可能な状態です: {status}");
                    Error("管理者として実行してみてください。");
                    return Fail();
                }

                var arch = process.GetArchitecture();
                Log($"アーキテクチャ: {arch}");

                process.Inject(dllPath, TypeName, MethodName);

                Log("✓ インジェクト成功!");
                Log("  DebugView (Sysinternals) でパッチのログを確認できます。");
            }
            catch (Exception ex)
            {
                Error($"インジェクト失敗: {ex.Message}");
                Error("管理者として実行してみてください。");
                return Fail();
            }

            Console.WriteLine();
            Console.Write("Enterキーで終了...");
            Console.ReadLine();
            return 0;
        }

        // ----------------------------------------------------------------------
        // osu! プロセスを検出する (最大 timeoutSeconds 秒待機)
        // ----------------------------------------------------------------------
        private static Process WaitForOsuProcess(int timeoutSeconds)
        {
            Console.Write("osu! を検索中");
            for (int i = 0; i < timeoutSeconds; i++)
            {
                var proc = FindOsuProcess();
                if (proc != null) { Console.WriteLine(); return proc; }
                Console.Write(".");
                Thread.Sleep(1000);
            }
            Console.WriteLine();
            return null;
        }

        private static Process FindOsuProcess()
        {
            return Process.GetProcesses().FirstOrDefault(p =>
            {
                try
                {
                    if (p.ProcessName.Equals("osu!", StringComparison.OrdinalIgnoreCase)) return true;
                    if (p.ProcessName.Equals("osu",  StringComparison.OrdinalIgnoreCase)) return true;
                    var file = Path.GetFileName(p.MainModule?.FileName ?? "");
                    return file.Equals("osu!.exe", StringComparison.OrdinalIgnoreCase);
                }
                catch { return false; }
            });
        }

        // ----------------------------------------------------------------------
        // OsuRelaxPatcher.dll のパスを解決する
        // ----------------------------------------------------------------------
        private static string ResolveDllPath()
        {
            var exeDir = AppDomain.CurrentDomain.BaseDirectory;
            var c1 = Path.Combine(exeDir, PatcherDll);
            if (File.Exists(c1)) return Path.GetFullPath(c1);

            var c2 = Path.Combine(Directory.GetCurrentDirectory(), PatcherDll);
            if (File.Exists(c2)) return Path.GetFullPath(c2);

            return null;
        }

        // ----------------------------------------------------------------------
        // ログ
        // ----------------------------------------------------------------------
        private static void Log(string msg) =>
            Console.WriteLine($"[Injector] {msg}");

        private static void Error(string msg)
        {
            var prev = Console.ForegroundColor;
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"[ERROR] {msg}");
            Console.ForegroundColor = prev;
        }

        private static int Fail()
        {
            Console.WriteLine();
            Console.Write("Enterキーで終了...");
            Console.ReadLine();
            return 1;
        }
    }
}
