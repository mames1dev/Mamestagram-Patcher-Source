// =============================================================================
// Mamestagram Patcher - MainWindow.xaml.cs
// GUI + パッチロジック統合 / exe単体動作 / 自動アップデート対応
// =============================================================================

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Media;
using HarmonyLib;
using HoLLy.ManagedInjector;

namespace MamestagPatcher
{
    public partial class MainWindow : Window
    {
        private const string Server          = "mamesosu.net";
        private const string GitHubOwner     = "mames1dev";
        private const string GitHubRepo      = "mamesosu-patcher";
        private const string CurrentVersion  = "1.0.2";
        private const string AssetName       = "mamesosu patcher.exe";

        private static readonly string SettingsFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".mamestagram_patcher");

        private static System.Threading.Mutex _mutex;
        private string _osuPath      = "";
        private bool   _isJapanese   = false;
        private string _latestVersion   = null;
        private string _latestDlUrl     = null;
        private CancellationTokenSource _cts;

        public MainWindow()
        {
            bool createdNew;
            _mutex = new System.Threading.Mutex(true, "MamestagPatcherMutex", out createdNew);
            if (!createdNew)
            {
                System.Windows.MessageBox.Show(
                    "Mamestagram Patcher is already running.",
                    "Mamestagram Patcher",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                System.Windows.Application.Current.Shutdown();
                return;
            }

            InitializeComponent();
            LoadSettings();
            UpdateLang();
            _ = CheckForUpdateAsync();
        }

        // ── 言語切替 ───────────────────────────────────────────────────
        private void Lang_Click(object sender, RoutedEventArgs e)
        {
            _isJapanese = !_isJapanese;
            UpdateLang();
            SaveSettings();
        }

        private void UpdateLang()
        {
            if (_isJapanese)
            {
                LangLabel.Text    = "JA";
                PathLabel.Text    = "osu! の場所";
                BrowseBtn.Content = "変更";
                if (StatusText.Text == "Waiting") StatusText.Text = "待機中";
                LaunchBtn.Content = "▶  起動 & パッチ適用";
                if (OsuPathBox.Text == "Auto detect") OsuPathBox.Text = "自動検出";
                if (_latestVersion != null)
                    VersionText.Text = "v" + CurrentVersion + "  ⬆ v" + _latestVersion + " に更新 (クリック)";
                else
                    VersionText.Text = "v" + CurrentVersion;
            }
            else
            {
                LangLabel.Text    = "EN";
                PathLabel.Text    = "osu! Location";
                BrowseBtn.Content = "Browse";
                if (StatusText.Text == "待機中") StatusText.Text = "Waiting";
                LaunchBtn.Content = "▶  Launch & Patch";
                if (OsuPathBox.Text == "自動検出") OsuPathBox.Text = "Auto detect";
                if (_latestVersion != null)
                    VersionText.Text = "v" + CurrentVersion + "  ⬆ v" + _latestVersion + " available (click)";
                else
                    VersionText.Text = "v" + CurrentVersion;
            }
        }

        // ── アップデートチェック ────────────────────────────────────────
        private async Task CheckForUpdateAsync()
        {
            try
            {
                var url  = "https://api.github.com/repos/" + GitHubOwner + "/" + GitHubRepo + "/releases/latest";
                var json = await Task.Run(() =>
                {
                    var wc = new WebClient();
                    wc.Headers.Add("User-Agent", "mamesosu-patcher");
                    return wc.DownloadString(url);
                });

                var tag   = ExtractJsonValue(json, "tag_name");
                var ver   = tag != null ? tag.TrimStart('v', 'V') : "";
                var dlUrl = ExtractAssetUrl(json, AssetName);

                if (!string.IsNullOrEmpty(ver) && ver != CurrentVersion && dlUrl != null)
                {
                    _latestVersion = ver;
                    _latestDlUrl   = dlUrl;
                    Dispatcher.Invoke(() =>
                    {
                        UpdateLang();
                        // アップデートダイアログを自動表示
                        ShowUpdateDialog();
                    });
                }
                else
                {
                    Dispatcher.Invoke(() => { VersionText.Text = "v" + CurrentVersion; });
                }
            }
            catch
            {
                Dispatcher.Invoke(() => { VersionText.Text = "v" + CurrentVersion; });
            }
        }

        private void VersionText_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (_latestDlUrl != null)
                ShowUpdateDialog();
        }

        private void ShowUpdateDialog()
        {
            var dialog = new UpdateDialog(_latestVersion, _isJapanese);
            dialog.Owner = this;
            if (dialog.ShowDialog() == true)
                _ = DoUpdateAsync();
        }

        private async Task DoUpdateAsync()
        {
            var msg = _isJapanese
                ? "v" + _latestVersion + " にアップデートしますか？"
                : "Update to v" + _latestVersion + "?";

            var result = System.Windows.MessageBox.Show(
                msg, "Mamestagram Patcher",
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result != MessageBoxResult.Yes) return;

            VersionText.Text    = _isJapanese ? "ダウンロード中..." : "Downloading...";
            LaunchBtn.IsEnabled = false;

            try
            {
                var selfPath = Assembly.GetExecutingAssembly().Location;
                var tmpPath  = selfPath + ".tmp";

                await Task.Run(() =>
                {
                    var wc = new WebClient();
                    wc.Headers.Add("User-Agent", "mamesosu-patcher");
                    wc.DownloadFile(_latestDlUrl, tmpPath);
                });

                var batPath = Path.Combine(Path.GetTempPath(), "mamesosu_update.bat");
                var bat = "@echo off\r\n"
                    + "timeout /t 1 /nobreak >nul\r\n"
                    + "move /y \"" + tmpPath + "\" \"" + selfPath + "\"\r\n"
                    + "start \"\" \"" + selfPath + "\"\r\n"
                    + "del \"%~f0\"\r\n";
                File.WriteAllText(batPath, bat, Encoding.ASCII);

                Process.Start(new ProcessStartInfo
                {
                    FileName       = "cmd.exe",
                    Arguments      = "/c \"" + batPath + "\"",
                    WindowStyle    = ProcessWindowStyle.Hidden,
                    CreateNoWindow = true,
                });

                System.Windows.Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(
                    "Update failed: " + ex.Message,
                    "Mamestagram Patcher",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                LaunchBtn.IsEnabled = true;
                UpdateLang();
            }
        }

        private static string ExtractJsonValue(string json, string key)
        {
            var search = "\"" + key + "\":\"";
            var idx = json.IndexOf(search);
            if (idx < 0) return null;
            idx += search.Length;
            var end = json.IndexOf("\"", idx);
            return end < 0 ? null : json.Substring(idx, end - idx);
        }

        private static string ExtractAssetUrl(string json, string fileName)
        {
            // まず指定ファイル名で探す
            var nameKey = "\"name\":\"" + fileName + "\"";
            var startIdx = json.IndexOf(nameKey);

            // 見つからなければ最初の .exe アセットを探す
            if (startIdx < 0)
            {
                var exeIdx = json.IndexOf(".exe\"");
                if (exeIdx >= 0)
                {
                    var nameStart = json.LastIndexOf("\"name\":\"", exeIdx);
                    if (nameStart >= 0) startIdx = nameStart;
                }
            }

            if (startIdx < 0) return null;
            var dlKey = "\"browser_download_url\":\"";
            var dlIdx = json.IndexOf(dlKey, startIdx);
            if (dlIdx < 0) return null;
            dlIdx += dlKey.Length;
            var end = json.IndexOf("\"", dlIdx);
            return end < 0 ? null : json.Substring(dlIdx, end - dlIdx);
        }

        // ── ウィンドウ操作 ─────────────────────────────────────────────
        private void Border_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
                DragMove();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            _cts?.Cancel();
            System.Windows.Application.Current.Shutdown();
        }

        // ── osu! パス選択 ──────────────────────────────────────────────
        private void BrowseOsu_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title  = "osu!.exe",
                Filter = "osu!.exe|osu!.exe|All files|*.*",
            };
            if (!string.IsNullOrEmpty(_osuPath) && File.Exists(_osuPath))
                dlg.InitialDirectory = Path.GetDirectoryName(_osuPath);

            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                _osuPath = dlg.FileName;
                OsuPathBox.Text = _osuPath;
                SaveSettings();
                SetStatus("osu! path set", "#FF00E5CC");
            }
        }

        // ── 起動 & パッチ ─────────────────────────────────────────────
        private async void Launch_Click(object sender, RoutedEventArgs e)
        {
            LaunchBtn.IsEnabled = false;
            _cts = new CancellationTokenSource();
            LogBox.Text = "";

            try
            {
                var osuExe = ResolveOsuExe();
                if (osuExe == null)
                {
                    SetStatus("osu!.exe not found", "#FFFF4466");
                    AppendLog("Please select osu!.exe.");
                    return;
                }

                var existingProc = FindOsuProcess();
                Process osuProc;

                if (existingProc != null)
                {
                    AppendLog("osu! PID=" + existingProc.Id);
                    osuProc = existingProc;
                }
                else
                {
                    AppendLog("Launching osu! -devserver " + Server);
                    SetStatus("Launching...", "#FFFFCC44");
                    Process.Start(new ProcessStartInfo
                    {
                        FileName  = osuExe,
                        Arguments = "-devserver " + Server,
                    });

                    SetStatus("Waiting for osu!...", "#FFFFCC44");
                    osuProc = await WaitForOsuReady(_cts.Token);
                    if (osuProc == null)
                    {
                        SetStatus("Timeout", "#FFFF4466");
                        return;
                    }
                }

                AppendLog("PID=" + osuProc.Id);
                SetStatus("Initializing...", "#FFFFCC44");
                await Task.Delay(4000, _cts.Token);

                SetStatus("Patching...", "#FFFFCC44");
                AppendLog("Injecting...");

                var selfPath = Assembly.GetExecutingAssembly().Location;
                await Task.Run(() =>
                {
                    var process = new InjectableProcess((uint)osuProc.Id);
                    var status  = process.GetStatus();
                    Dispatcher.Invoke(() => AppendLog("Status: " + status));
                    if (status != ProcessStatus.Ok)
                        throw new Exception("Cannot inject: " + status);
                    process.Inject(selfPath, "MamestagPatcher.PatchEntry", "Initialize");
                }, _cts.Token);

                SetStatus("✓ Done!", "#FF00E5CC");
                AppendLog("Done!");

                await Task.Delay(2000);
                Dispatcher.Invoke(() => System.Windows.Application.Current.Shutdown());
            }
            catch (OperationCanceledException)
            {
                SetStatus("Cancelled", "#FF888888");
            }
            catch (Exception ex)
            {
                SetStatus("Error", "#FFFF4466");
                AppendLog(ex.Message);
            }
            finally
            {
                LaunchBtn.IsEnabled = true;
            }
        }

        private async Task<Process> WaitForOsuReady(CancellationToken ct)
        {
            for (int i = 0; i < 30; i++)
            {
                ct.ThrowIfCancellationRequested();
                var p = FindOsuProcess();
                if (p != null) return p;
                await Task.Delay(1000, ct);
                Dispatcher.Invoke(() => AppendLog((i + 1) + "s..."));
            }
            return null;
        }

        private static Process FindOsuProcess() =>
            Process.GetProcesses().FirstOrDefault(p =>
            {
                try
                {
                    if (p.ProcessName.Equals("osu!", StringComparison.OrdinalIgnoreCase)) return true;
                    if (p.ProcessName.Equals("osu",  StringComparison.OrdinalIgnoreCase)) return true;
                    return Path.GetFileName(p.MainModule?.FileName ?? "")
                               .Equals("osu!.exe", StringComparison.OrdinalIgnoreCase);
                }
                catch { return false; }
            });

        private string ResolveOsuExe()
        {
            if (!string.IsNullOrEmpty(_osuPath) && File.Exists(_osuPath)) return _osuPath;

            string[] candidates = {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "osu!", "osu!.exe"),
                @"C:\Program Files\osu!\osu!.exe",
                @"C:\Program Files (x86)\osu!\osu!.exe",
            };
            var found = candidates.FirstOrDefault(File.Exists);
            if (found != null)
            {
                _osuPath = found;
                OsuPathBox.Text = found;
                SaveSettings();
                AppendLog("Auto: " + found);
                return found;
            }

            var proc = FindOsuProcess();
            if (proc != null)
            {
                try
                {
                    var path = proc.MainModule?.FileName;
                    if (path != null && File.Exists(path))
                    {
                        _osuPath = path;
                        OsuPathBox.Text = path;
                        return path;
                    }
                }
                catch { }
            }
            return null;
        }

        private void SetStatus(string text, string colorHex)
        {
            Dispatcher.Invoke(() =>
            {
                StatusText.Text = text;
                var color = (Color)ColorConverter.ConvertFromString(colorHex);
                StatusDot.Fill      = new SolidColorBrush(color);
                StatusText.Foreground = new SolidColorBrush(color);
            });
        }

        private void AppendLog(string msg) =>
            Dispatcher.Invoke(() => { LogBox.Text += "> " + msg + "\n"; });

        private void SaveSettings()
        {
            try { File.WriteAllLines(SettingsFile, new[] { "osuPath=" + _osuPath, "lang=" + (_isJapanese ? "ja" : "en") }); }
            catch { }
        }

        private void LoadSettings()
        {
            try
            {
                if (!File.Exists(SettingsFile)) return;
                foreach (var line in File.ReadAllLines(SettingsFile))
                {
                    var idx = line.IndexOf('=');
                    if (idx < 0) continue;
                    var key = line.Substring(0, idx).Trim();
                    var val = line.Substring(idx + 1).Trim();
                    if (key == "osuPath" && !string.IsNullOrEmpty(val) && File.Exists(val))
                    {
                        _osuPath = val;
                        OsuPathBox.Text = val;
                    }
                    if (key == "lang" && val == "ja") _isJapanese = true;
                }
            }
            catch { }
        }
    }

    // =========================================================================
    // パッチエントリポイント (osu!プロセス内で呼ばれる)
    // =========================================================================
    public static class PatchEntry
    {
        public static int Initialize(string args)
        {
            try
            {
                PatchLog.Info("Mamestagram Patcher starting");

                var osu = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a =>
                {
                    try
                    {
                        var name = a.GetName().Name ?? "";
                        var loc  = a.Location ?? "";
                        return name.Equals("osu!", StringComparison.OrdinalIgnoreCase)
                            || name.Equals("osu",  StringComparison.OrdinalIgnoreCase)
                            || loc.EndsWith("osu!.exe", StringComparison.OrdinalIgnoreCase);
                    }
                    catch { return false; }
                });

                if (osu == null) { PatchLog.Error("osu! assembly not found"); return 1; }
                PatchLog.Info("Assembly: " + osu.GetName().Name);

                var harmony = new Harmony("com.mamestagram.patcher");
                int ok = 0;

                ok += PatchHelper.ApplyTranspiler(harmony, osu, "1.Miss",       Sigs.Miss,       Sigs.MissNoop,       nameof(Patches.MissTranspiler));
                ok += PatchHelper.ApplyTranspiler(harmony, osu, "2.ComboBreak", Sigs.ComboBreak, Sigs.ComboBreakNoop, nameof(Patches.ComboBreakTranspiler));
                ok += PatchHelper.ApplyTranspiler(harmony, osu, "3.Fail",       Sigs.AllowFail,  Sigs.AllowFailNoop,  nameof(Patches.AllowFailTranspiler));
                ok += PatchHelper.ApplyTranspiler(harmony, osu, "4.Score",      Sigs.SaveScore,  Sigs.SaveScoreNoop,  nameof(Patches.SaveScoreTranspiler));
                ok += PatchHelper.ApplyPostfix   (harmony, osu, "5.Ranking",    Sigs.AllowRanking,                   nameof(Patches.AllowRankingPostfix));

                PatchLog.Info("Done: " + ok + "/5 patches applied");
            }
            catch (Exception ex)
            {
                PatchLog.Error("Initialize failed: " + ex.Message);
                return 1;
            }
            return 0;
        }
    }

    // =========================================================================
    // パッチ本体
    // =========================================================================
    public static class Patches
    {
        public static IEnumerable<CodeInstruction> MissTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            PatchLog.Info("MissTranspiler: " + (original?.DeclaringType?.Name ?? "") + "." + (original?.Name ?? ""));
            return instructions.NoopAfter(Sigs.Miss.Take(Sigs.Miss.Length - (int)Sigs.MissNoop).ToArray(), Sigs.MissNoop);
        }

        public static IEnumerable<CodeInstruction> ComboBreakTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            PatchLog.Info("ComboBreakTranspiler: " + (original?.DeclaringType?.Name ?? "") + "." + (original?.Name ?? ""));
            return instructions.NoopAfter(Sigs.ComboBreak.Take(Sigs.ComboBreak.Length - (int)Sigs.ComboBreakNoop).ToArray(), Sigs.ComboBreakNoop);
        }

        public static IEnumerable<CodeInstruction> AllowFailTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            PatchLog.Info("AllowFailTranspiler: " + (original?.DeclaringType?.Name ?? "") + "." + (original?.Name ?? ""));
            return instructions.NoopAfter(Sigs.AllowFail.Take(Sigs.AllowFail.Length - (int)Sigs.AllowFailNoop).ToArray(), Sigs.AllowFailNoop);
        }

        public static IEnumerable<CodeInstruction> SaveScoreTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            PatchLog.Info("SaveScoreTranspiler: " + (original?.DeclaringType?.Name ?? "") + "." + (original?.Name ?? ""));
            return instructions.NoopAfter(Sigs.SaveScore.Take(Sigs.SaveScore.Length - (int)Sigs.SaveScoreNoop).ToArray(), Sigs.SaveScoreNoop);
        }

        public static void AllowRankingPostfix(ref bool __result) => __result = true;
    }

    internal static class TranspilerExt
    {
        public static IEnumerable<CodeInstruction> NoopAfter(
            this IEnumerable<CodeInstruction> source, OpCode[] anchor, uint count)
        {
            var list    = source.ToList();
            int matched = 0, start = -1;
            for (int i = 0; i < list.Count; i++)
            {
                matched = (list[i].opcode == anchor[matched]) ? matched + 1 : 0;
                if (matched == anchor.Length) { start = i + 1; break; }
            }
            if (start >= 0)
            {
                int end = Math.Min(start + (int)count, list.Count);
                for (int i = start; i < end; i++) { list[i].opcode = OpCodes.Nop; list[i].operand = null; }
            }
            return list;
        }
    }

    internal static class Sigs
    {
        public static readonly OpCode[] Miss = { OpCodes.Ldarg_1, OpCodes.Ldc_I4_8, OpCodes.Callvirt, OpCodes.Stloc_S, OpCodes.Ldloc_0, OpCodes.Ldc_I4, OpCodes.Bne_Un, OpCodes.Ldsfld, OpCodes.Brtrue, OpCodes.Ldsfld, OpCodes.Brtrue };
        public const uint MissNoop = 4;

        public static readonly OpCode[] ComboBreak = { OpCodes.Ldarg_0, OpCodes.Ldfld, OpCodes.Callvirt, OpCodes.Ldc_I4_S, OpCodes.Ble_S, OpCodes.Ldsfld, OpCodes.Brtrue_S, OpCodes.Ldsfld, OpCodes.Brtrue_S };
        public const uint ComboBreakNoop = 4;

        public static readonly OpCode[] AllowFail = { OpCodes.And, OpCodes.Ldc_I4_0, OpCodes.Cgt, OpCodes.Brtrue_S, OpCodes.Ldsfld, OpCodes.Brtrue_S, OpCodes.Ldsfld, OpCodes.Brtrue_S };
        public const uint AllowFailNoop = 4;

        public static readonly OpCode[] SaveScore = { OpCodes.Ldarg_0, OpCodes.Ldfld, OpCodes.Ldfld, OpCodes.Brfalse, OpCodes.Ldarg_0, OpCodes.Ldfld, OpCodes.Brtrue, OpCodes.Ldsfld, OpCodes.Ldfld, OpCodes.Call, OpCodes.Ldc_I4, OpCodes.Stloc_2, OpCodes.Stloc_1, OpCodes.Ldloc_1, OpCodes.Ldloc_2, OpCodes.And, OpCodes.Ldc_I4_0, OpCodes.Cgt, OpCodes.Brtrue, OpCodes.Ldsfld, OpCodes.Ldfld, OpCodes.Call, OpCodes.Ldc_I4, OpCodes.Stloc_2, OpCodes.Stloc_1, OpCodes.Ldloc_1, OpCodes.Ldloc_2, OpCodes.And, OpCodes.Ldc_I4_0, OpCodes.Cgt, OpCodes.Brtrue };
        public const uint SaveScoreNoop = 24;

        public static readonly OpCode[] AllowRanking = { OpCodes.Ldloc_2, OpCodes.And, OpCodes.Ldc_I4_0, OpCodes.Cgt, OpCodes.Brfalse_S, OpCodes.Ldc_I4_0, OpCodes.Ret, OpCodes.Ldc_I4, OpCodes.Ldarg_0, OpCodes.Stloc_2, OpCodes.Stloc_1, OpCodes.Ldloc_1, OpCodes.Ldloc_2 };
    }

    internal static class OpCodeMatcher
    {
        private static readonly BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        public static MethodInfo Find(Assembly asm, OpCode[] sig)
        {
            foreach (var type in SafeTypes(asm))
            foreach (var m in SafeMethods(type))
            {
                try
                {
                    var il = m.GetMethodBody()?.GetILAsByteArray();
                    if (il == null || m.IsAbstract) continue;
                    if (Matches(il, sig)) return m;
                }
                catch { }
            }
            return null;
        }

        private static bool Matches(byte[] il, OpCode[] sig)
        {
            int n = 0;
            foreach (var op in new ILReader(il).Read())
            {
                n = (op == sig[n]) ? n + 1 : 0;
                if (n == sig.Length) return true;
            }
            return false;
        }

        public static IEnumerable<Type> SafeTypes(Assembly asm)
        {
            try   { return asm.GetTypes(); }
            catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null); }
            catch { return Enumerable.Empty<Type>(); }
        }

        private static IEnumerable<MethodInfo> SafeMethods(Type t)
        {
            try   { return t.GetMethods(All); }
            catch { return Enumerable.Empty<MethodInfo>(); }
        }
    }

    internal static class PatchHelper
    {
        private static readonly BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        public static int ApplyTranspiler(Harmony harmony, Assembly asm, string label, OpCode[] sig, uint noop, string name)
        {
            PatchLog.Info("[" + label + "] scanning...");
            var method = OpCodeMatcher.Find(asm, sig);
            if (method == null) { PatchLog.Warn("[" + label + "] not found"); return 0; }
            PatchLog.Info("[" + label + "] found: " + method.DeclaringType?.Name + "." + method.Name + " 0x" + method.MetadataToken.ToString("X8"));

            MethodInfo target = method;
            if (method.IsVirtual && method.DeclaringType != null)
            {
                var d = method.DeclaringType.GetMethod(method.Name, All, null, method.GetParameters().Select(p => p.ParameterType).ToArray(), null);
                if (d != null) target = d;
            }

            try
            {
                harmony.Patch(target, transpiler: new HarmonyMethod(typeof(Patches), name));
                PatchLog.Info("[" + label + "] OK");
                return 1;
            }
            catch (Exception ex)
            {
                PatchLog.Error("[" + label + "] failed: " + ex.Message);
                return TryDeclared(harmony, asm, label, ex.Message, name, false);
            }
        }

        public static int ApplyPostfix(Harmony harmony, Assembly asm, string label, OpCode[] sig, string name)
        {
            PatchLog.Info("[" + label + "] scanning...");
            var method = OpCodeMatcher.Find(asm, sig);
            if (method == null) { PatchLog.Warn("[" + label + "] not found"); return 0; }
            PatchLog.Info("[" + label + "] found: " + method.DeclaringType?.Name + "." + method.Name);
            try
            {
                harmony.Patch(method, postfix: new HarmonyMethod(typeof(Patches), name));
                PatchLog.Info("[" + label + "] OK");
                return 1;
            }
            catch (Exception ex)
            {
                PatchLog.Error("[" + label + "] failed: " + ex.Message);
                return TryDeclared(harmony, asm, label, ex.Message, name, true);
            }
        }

        private static int TryDeclared(Harmony harmony, Assembly asm, string label, string errMsg, string patchName, bool isPostfix)
        {
            try
            {
                var idx = errMsg.IndexOf("Patch the declared method ");
                if (idx < 0) return 0;
                var rest = errMsg.Substring(idx + "Patch the declared method ".Length);
                var col  = rest.IndexOf("::");
                if (col < 0) return 0;
                var raw  = rest.Substring(0, col).Trim();
                var sp   = raw.LastIndexOf(' ');
                var cls  = sp >= 0 ? raw.Substring(sp + 1) : raw;
                var par  = rest.IndexOf('(', col);
                var mn   = par >= 0 ? rest.Substring(col + 2, par - col - 2) : rest.Substring(col + 2);

                PatchLog.Info("[" + label + "] retry: " + cls + "::" + mn);
                foreach (var type in OpCodeMatcher.SafeTypes(asm))
                {
                    if (!type.Name.Equals(cls, StringComparison.Ordinal)) continue;
                    var found = type.GetMethods(All).FirstOrDefault(m => m.Name == mn);
                    if (found == null) continue;
                    if (isPostfix)
                        harmony.Patch(found, postfix: new HarmonyMethod(typeof(Patches), patchName));
                    else
                        harmony.Patch(found, transpiler: new HarmonyMethod(typeof(Patches), patchName));
                    PatchLog.Info("[" + label + "] OK (retry)");
                    return 1;
                }
            }
            catch (Exception ex2) { PatchLog.Error("[" + label + "] retry failed: " + ex2.Message); }
            return 0;
        }
    }

    internal class ILReader
    {
        private static readonly OpCode[] One = new OpCode[0xe1];
        private static readonly OpCode[] Two = new OpCode[0x1f];

        static ILReader()
        {
            foreach (var fi in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (fi.FieldType != typeof(OpCode)) continue;
                var op = (OpCode)fi.GetValue(null);
                if (op.OpCodeType == OpCodeType.Nternal) continue;
                if (op.Size == 1) One[op.Value & 0xff] = op;
                else              Two[op.Value & 0xff] = op;
            }
        }

        private readonly byte[] _il;
        public ILReader(byte[] il) { _il = il; }

        public IEnumerable<OpCode> Read()
        {
            int pos = 0;
            while (pos < _il.Length)
            {
                byte b  = _il[pos++];
                var  op = b != 0xfe ? One[b] : Two[_il[pos++]];
                switch (op.OperandType)
                {
                    case OperandType.InlineSwitch:
                        int n = _il[pos]|(_il[pos+1]<<8)|(_il[pos+2]<<16)|(_il[pos+3]<<24);
                        pos += 4 + n * 4; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR:             pos += 8; break;
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineField:
                    case OperandType.InlineI:
                    case OperandType.InlineMethod:
                    case OperandType.InlineString:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                    case OperandType.InlineSig:
                    case OperandType.ShortInlineR:        pos += 4; break;
                    case OperandType.InlineVar:            pos += 2; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar:      pos += 1; break;
                }
                yield return op;
            }
        }
    }

    internal static class PatchLog
    {
        public static void Info(string msg)  => System.Diagnostics.Debug.WriteLine("[MamestagPatcher][INFO ] " + msg);
        public static void Warn(string msg)  => System.Diagnostics.Debug.WriteLine("[MamestagPatcher][WARN ] " + msg);
        public static void Error(string msg) => System.Diagnostics.Debug.WriteLine("[MamestagPatcher][ERROR] " + msg);
    }
}
