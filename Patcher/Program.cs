// =============================================================================
// OsuRelaxPatcher / Program.cs
// osu!stable Relax パッチ (本家 osu-patcher のシグネチャを移植)
//
// ■ ビルド: dotnet build Patcher\OsuRelaxPatcher.csproj -c Release
// ■ 対象  : osu!stable (32bit / .NET Framework 4.x) + devserver/offline 専用
// ■ Bancho(公式)での使用は禁止
// =============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace OsuRelaxPatcher
{
    // =========================================================================
    // ロガー
    // =========================================================================
    internal static class Log
    {
        private static readonly string LogPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            "osu_relax_patcher.log");

        static Log()
        {
            try { File.WriteAllText(LogPath, $"=== OsuRelaxPatcher ログ開始 {DateTime.Now} ===\n"); }
            catch { }
        }

        internal static void Info(string msg)  => Write("INFO ", msg);
        internal static void Warn(string msg)  => Write("WARN ", msg);
        internal static void Error(string msg) => Write("ERROR", msg);

        private static void Write(string level, string msg)
        {
            var line = $"[OsuRelaxPatcher][{level}] {msg}";
            System.Diagnostics.Debug.WriteLine(line);
            try { Console.WriteLine(line); } catch { }
            try { File.AppendAllText(LogPath, line + "\n"); } catch { }
        }
    }

    // =========================================================================
    // OpCodeReader  ─ 本家移植 (オペランドを正確にスキップして OpCode だけ列挙)
    // =========================================================================
    internal class OpCodeReader
    {
        private static readonly OpCode[] OneByteOpcodes = new OpCode[0xe1];
        private static readonly OpCode[] TwoByteOpcodes = new OpCode[0x1f];

        static OpCodeReader()
        {
            foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.FieldType != typeof(OpCode)) continue;
                var op = (OpCode)field.GetValue(null);
                if (op.OpCodeType == OpCodeType.Nternal) continue;
                if (op.Size == 1) OneByteOpcodes[op.Value & 0xff] = op;
                else              TwoByteOpcodes[op.Value & 0xff] = op;
            }
        }

        private readonly byte[] _il;
        private int _pos;

        public OpCodeReader(byte[] il) { _il = il; _pos = 0; }

        public IEnumerable<OpCode> GetOpCodes()
        {
            while (_pos < _il.Length)
            {
                var op = ReadOpCode();
                AdvanceOperand(op);
                yield return op;
            }
        }

        private OpCode ReadOpCode()
        {
            byte b = _il[_pos++];
            return b != 0xfe ? OneByteOpcodes[b] : TwoByteOpcodes[_il[_pos++]];
        }

        private void AdvanceOperand(OpCode op)
        {
            switch (op.OperandType)
            {
                case OperandType.InlineSwitch:
                    int n = _il[_pos]|(_il[_pos+1]<<8)|(_il[_pos+2]<<16)|(_il[_pos+3]<<24);
                    _pos += 4 + n * 4; break;
                case OperandType.InlineI8:
                case OperandType.InlineR:         _pos += 8; break;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.InlineSig:
                case OperandType.ShortInlineR:    _pos += 4; break;
                case OperandType.InlineVar:        _pos += 2; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:  _pos += 1; break;
                case OperandType.InlineNone:       break;
            }
        }
    }

    // =========================================================================
    // OpCodeMatcher  ─ OpCode列のみでメソッドを検索 (オペランド値は無視)
    // =========================================================================
    internal static class OpCodeMatcher
    {
        private static readonly BindingFlags Flags =
            BindingFlags.Instance | BindingFlags.Static |
            BindingFlags.Public   | BindingFlags.NonPublic;

        /// <summary>
        /// シグネチャに一致するメソッドを返す。
        /// isVirtual=true の場合、仮想メソッドの「宣言元」ではなく
        /// 実際の IL を持つ実装クラスのメソッドを返す。
        /// </summary>
        public static MethodInfo FindMethod(Assembly asm, OpCode[] signature)
        {
            foreach (var type in SafeGetTypes(asm))
            foreach (var method in SafeGetMethods(type))
            {
                try
                {
                    var body = method.GetMethodBody();
                    if (body == null) continue;
                    var il = body.GetILAsByteArray();
                    if (il == null) continue;
                    if (Matches(il, signature))
                    {
                        // 抽象メソッド(IL なし)は除外済みだが念のため確認
                        if (method.IsAbstract) continue;
                        return method;
                    }
                }
                catch { }
            }
            return null;
        }

        private static bool Matches(byte[] il, OpCode[] sig)
        {
            int matched = 0;
            foreach (var op in new OpCodeReader(il).GetOpCodes())
            {
                if (op == sig[matched]) { matched++; }
                else                   { matched = 0; }
                if (matched == sig.Length) return true;
            }
            return false;
        }

        private static int ApplyPostfix(Harmony harmony, Assembly asm,
            string label, OpCode[] sig, string postfixName)
        {
            Log.Info($"[{label}] スキャン中...");
            var method = OpCodeMatcher.FindMethod(asm, sig);
            if (method == null)
            {
                Log.Warn($"[{label}] メソッドが見つかりませんでした");
                return 0;
            }
            Log.Info($"[{label}] 発見: {method.DeclaringType?.Name}.{method.Name} " +
                     $"Token=0x{method.MetadataToken:X8}");
            try
            {
                harmony.Patch(method,
                    postfix: new HarmonyMethod(typeof(RelaxPatches), postfixName));
                Log.Info($"[{label}] ✓ 適用完了");
                return 1;
            }
            catch (Exception ex)
            {
                Log.Error($"[{label}] パッチ失敗: {ex.Message}");
                try
                {
                    var baseMethod = method.GetBaseDefinition();
                    if (baseMethod != null && baseMethod != method)
                    {
                        harmony.Patch(baseMethod,
                            postfix: new HarmonyMethod(typeof(RelaxPatches), postfixName));
                        Log.Info($"[{label}] ✓ 適用完了 (BaseDefinition)");
                        return 1;
                    }
                }
                catch (Exception ex2)
                {
                    Log.Error($"[{label}] 再試行失敗: {ex2.Message}");
                }
                return 0;
            }
        }

        private static IEnumerable<Type> SafeGetTypes(Assembly asm)
        {
            try   { return asm.GetTypes(); }
            catch (ReflectionTypeLoadException e)
                  { return e.Types.Where(t => t != null); }
            catch { return Enumerable.Empty<Type>(); }
        }

        private static IEnumerable<MethodInfo> SafeGetMethods(Type t)
        {
            try   { return t.GetMethods(Flags); }
            catch { return Enumerable.Empty<MethodInfo>(); }
        }
    }

    // =========================================================================
    // NoopAfterSignature 拡張  ─ 本家移植
    // シグネチャ(先頭部分)の末尾の次から count 命令を Nop にする
    // =========================================================================
    internal static class TranspilerExtensions
    {
        public static IEnumerable<CodeInstruction> NoopAfterSignature(
            this IEnumerable<CodeInstruction> source,
            OpCode[] signature,
            uint count)
        {
            var list = source.ToList();
            int matched = 0;
            bool found  = false;
            int noopStart = -1;

            // まずシグネチャの終端位置を探す
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].opcode == signature[matched])
                {
                    matched++;
                    if (matched == signature.Length)
                    {
                        noopStart = i + 1; // シグネチャの次の命令から
                        found = true;
                        break;
                    }
                }
                else
                {
                    matched = 0;
                }
            }

            if (!found)
            {
                Log.Warn("NoopAfterSignature: シグネチャが見つかりませんでした");
                foreach (var inst in list) yield return inst;
                yield break;
            }

            int noopEnd = noopStart + (int)count;
            if (noopEnd > list.Count)
            {
                Log.Warn($"NoopAfterSignature: count={count} がメソッド末尾を超えています (noopStart={noopStart}, total={list.Count})");
                noopEnd = list.Count;
            }

            for (int i = 0; i < list.Count; i++)
            {
                if (i >= noopStart && i < noopEnd)
                {
                    list[i].opcode  = OpCodes.Nop;
                    list[i].operand = null;
                }
                yield return list[i];
            }
        }
    }

    // =========================================================================
    // シグネチャ定義  ─ 本家 osu-patcher から直接移植
    // =========================================================================
    internal static class Sigs
    {
        // ---------------------------------------------------------------
        // 1. Miss 表示  (AllowRelaxDrawMisses)
        //    末尾4命令 (Ldsfld,Brtrue,Ldsfld,Brtrue) を Nop
        // ---------------------------------------------------------------
        public static readonly OpCode[] Miss =
        {
            OpCodes.Ldarg_1,
            OpCodes.Ldc_I4_8,
            OpCodes.Callvirt,
            OpCodes.Stloc_S,
            OpCodes.Ldloc_0,
            OpCodes.Ldc_I4,
            OpCodes.Bne_Un,
            // ↓ ここから4命令をNop
            OpCodes.Ldsfld,
            OpCodes.Brtrue,
            OpCodes.Ldsfld,
            OpCodes.Brtrue,
        };
        public const uint MissNoop = 4;

        // ---------------------------------------------------------------
        // 2. コンボブレイク音  (AllowRelaxComboBreakSound)
        //    末尾4命令 (Ldsfld,Brtrue_S,Ldsfld,Brtrue_S) を Nop
        // ---------------------------------------------------------------
        public static readonly OpCode[] ComboBreak =
        {
            OpCodes.Ldarg_0,
            OpCodes.Ldfld,
            OpCodes.Callvirt,
            OpCodes.Ldc_I4_S,
            OpCodes.Ble_S,
            // ↓ ここから4命令をNop
            OpCodes.Ldsfld,
            OpCodes.Brtrue_S,
            OpCodes.Ldsfld,
            OpCodes.Brtrue_S,
        };
        public const uint ComboBreakNoop = 4;

        // ---------------------------------------------------------------
        // 3. Fail 許可  (AllowRelaxFailing)
        //    末尾4命令 (Ldsfld,Brtrue_S,Ldsfld,Brtrue_S) を Nop
        // ---------------------------------------------------------------
        public static readonly OpCode[] AllowFail =
        {
            OpCodes.And,
            OpCodes.Ldc_I4_0,
            OpCodes.Cgt,
            OpCodes.Brtrue_S,
            // ↓ ここから4命令をNop
            OpCodes.Ldsfld,
            OpCodes.Brtrue_S,
            OpCodes.Ldsfld,
            OpCodes.Brtrue_S,
        };
        public const uint AllowFailNoop = 4;

        // ---------------------------------------------------------------
        // 4. スコア保存  (AutoSaveRelaxScores)
        //    末尾24命令を Nop
        // ---------------------------------------------------------------
        public static readonly OpCode[] SaveScore =
        {
            OpCodes.Ldarg_0,
            OpCodes.Ldfld,
            OpCodes.Ldfld,
            OpCodes.Brfalse,
            OpCodes.Ldarg_0,
            OpCodes.Ldfld,
            OpCodes.Brtrue,
            // ↓ ここから24命令をNop
            OpCodes.Ldsfld,
            OpCodes.Ldfld,
            OpCodes.Call,
            OpCodes.Ldc_I4,
            OpCodes.Stloc_2,
            OpCodes.Stloc_1,
            OpCodes.Ldloc_1,
            OpCodes.Ldloc_2,
            OpCodes.And,
            OpCodes.Ldc_I4_0,
            OpCodes.Cgt,
            OpCodes.Brtrue,
            OpCodes.Ldsfld,
            OpCodes.Ldfld,
            OpCodes.Call,
            OpCodes.Ldc_I4,
            OpCodes.Stloc_2,
            OpCodes.Stloc_1,
            OpCodes.Ldloc_1,
            OpCodes.Ldloc_2,
            OpCodes.And,
            OpCodes.Ldc_I4_0,
            OpCodes.Cgt,
            OpCodes.Brtrue,
        };
        public const uint SaveScoreNoop = 24;

        // ---------------------------------------------------------------
        // 5. ランキングパネル表示 (ModManager.AllowRanking)
        //    Relax/Autopilot でもランキング画面を表示できるようにする。
        //    AllowRanking() の戻り値を Postfix で強制 true にする。
        //
        //    本家 Stub のシグネチャ (ModManager.AllowRanking):
        //      Ldloc_2, And, Ldc_I4_0, Cgt, Brfalse_S,
        //      Ldc_I4_0, Ret, Ldc_I4, Ldarg_0, Stloc_2, Stloc_1, Ldloc_1, Ldloc_2
        // ---------------------------------------------------------------
        public static readonly OpCode[] AllowRanking =
        {
            OpCodes.Ldloc_2,
            OpCodes.And,
            OpCodes.Ldc_I4_0,
            OpCodes.Cgt,
            OpCodes.Brfalse_S,
            OpCodes.Ldc_I4_0,
            OpCodes.Ret,
            OpCodes.Ldc_I4,
            OpCodes.Ldarg_0,
            OpCodes.Stloc_2,
            OpCodes.Stloc_1,
            OpCodes.Ldloc_1,
            OpCodes.Ldloc_2,
        };
    }

    // =========================================================================
    // Harmony パッチ本体
    // =========================================================================
    public static class RelaxPatches
    {
        public static IEnumerable<CodeInstruction> MissTranspiler(
            IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            Log.Info($"[MissTranspiler] {original.DeclaringType?.Name}.{original.Name}");
            // シグネチャの「Nopにする部分の手前まで」をアンカーとして渡す
            var anchor = Sigs.Miss.Take(Sigs.Miss.Length - (int)Sigs.MissNoop).ToArray();
            return instructions.NoopAfterSignature(anchor, Sigs.MissNoop);
        }

        public static IEnumerable<CodeInstruction> ComboBreakTranspiler(
            IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            Log.Info($"[ComboBreakTranspiler] {original.DeclaringType?.Name}.{original.Name}");
            var anchor = Sigs.ComboBreak.Take(Sigs.ComboBreak.Length - (int)Sigs.ComboBreakNoop).ToArray();
            return instructions.NoopAfterSignature(anchor, Sigs.ComboBreakNoop);
        }

        public static IEnumerable<CodeInstruction> AllowFailTranspiler(
            IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            Log.Info($"[AllowFailTranspiler] {original.DeclaringType?.Name}.{original.Name}");
            var anchor = Sigs.AllowFail.Take(Sigs.AllowFail.Length - (int)Sigs.AllowFailNoop).ToArray();
            return instructions.NoopAfterSignature(anchor, Sigs.AllowFailNoop);
        }

        public static IEnumerable<CodeInstruction> SaveScoreTranspiler(
            IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            Log.Info($"[SaveScoreTranspiler] {original.DeclaringType?.Name}.{original.Name}");
            var anchor = Sigs.SaveScore.Take(Sigs.SaveScore.Length - (int)Sigs.SaveScoreNoop).ToArray();
            return instructions.NoopAfterSignature(anchor, Sigs.SaveScoreNoop);
        }

        public static void AllowRankingPostfix(ref bool __result)
        {
            // ランキング表示判定を常に true (= 表示する) にする
            __result = true;
        }
    }

    // =========================================================================
    // エントリポイント
    // =========================================================================
    public static class Program
    {
        private const string HarmonyId = "com.osu.relaxpatcher";

        public static int Initialize(string args)
        {
            try
            {
                Log.Info("===========================================");
                Log.Info("  osu! Relax Patcher 起動");
                Log.Info("===========================================");

                var osu = FindOsuAssembly();
                if (osu == null)
                {
                    Log.Error("osu! アセンブリが見つかりません。");
                    return 1;
                }
                Log.Info($"アセンブリ: {osu.GetName().Name}  ({osu.Location})");

                var harmony = new Harmony(HarmonyId);
                int ok = 0;

                ok += Apply(harmony, osu, "1.Miss 表示",
                    Sigs.Miss, nameof(RelaxPatches.MissTranspiler));

                ok += Apply(harmony, osu, "2.コンボブレイク音",
                    Sigs.ComboBreak, nameof(RelaxPatches.ComboBreakTranspiler));

                ok += Apply(harmony, osu, "3.Fail 許可",
                    Sigs.AllowFail, nameof(RelaxPatches.AllowFailTranspiler));

                ok += Apply(harmony, osu, "4.スコア保存",
                    Sigs.SaveScore, nameof(RelaxPatches.SaveScoreTranspiler));

                ok += ApplyPostfix(harmony, osu, "5.ランキングパネル",
                    Sigs.AllowRanking, nameof(RelaxPatches.AllowRankingPostfix));

                Log.Info("===========================================");
                Log.Info($"  完了: {ok}/5 パッチ適用");
                if (ok < 4) Log.Warn("  未適用パッチあり");
                Log.Info("===========================================");
            }
            catch (Exception ex)
            {
                Log.Error($"Initialize 失敗: {ex}");
                return 1;
            }
            return 0;
        }

        private static int Apply(Harmony harmony, Assembly asm,
            string label, OpCode[] sig, string transpilerName)
        {
            Log.Info($"[{label}] スキャン中...");
            var method = OpCodeMatcher.FindMethod(asm, sig);
            if (method == null)
            {
                Log.Warn($"[{label}] メソッドが見つかりませんでした");
                return 0;
            }
            Log.Info($"[{label}] 発見: {method.DeclaringType?.Name}.{method.Name} " +
                     $"Token=0x{method.MetadataToken:X8}");

            // "You can only patch implemented methods" エラー対策:
            // 見つかったメソッドが override されている場合、
            // Harmony には DeclaringType 上の宣言メソッドを渡す必要がある
            MethodInfo target = method;
            if (method.IsVirtual && method.DeclaringType != null)
            {
                // 宣言元クラスの同名・同シグネチャのメソッドを取得
                var declared = method.DeclaringType.GetMethod(
                    method.Name,
                    BindingFlags.Instance | BindingFlags.Static |
                    BindingFlags.Public   | BindingFlags.NonPublic,
                    null,
                    method.GetParameters().Select(p => p.ParameterType).ToArray(),
                    null);
                if (declared != null) target = declared;
            }

            try
            {
                harmony.Patch(target,
                    transpiler: new HarmonyMethod(typeof(RelaxPatches), transpilerName));
                Log.Info($"[{label}] ✓ 適用完了");
                return 1;
            }
            catch (Exception ex)
            {
                Log.Error($"[{label}] パッチ失敗: {ex.Message}");
                Log.Info($"[{label}] 宣言元メソッドで再試行中...");
                try
                {
                    var paramTypes = method.GetParameters()
                        .Select(p => p.ParameterType).ToArray();

                    // 試行1: GetBaseDefinition()
                    var baseMethod = method.GetBaseDefinition();
                    if (baseMethod != null && baseMethod != method)
                    {
                        harmony.Patch(baseMethod,
                            transpiler: new HarmonyMethod(typeof(RelaxPatches), transpilerName));
                        Log.Info($"[{label}] ✓ 適用完了 (BaseDefinition)");
                        return 1;
                    }

                    // 試行2: 親クラス(BaseType)を遡る
                    var baseType = method.DeclaringType?.BaseType;
                    while (baseType != null)
                    {
                        var candidate = baseType.GetMethods(
                            BindingFlags.Instance | BindingFlags.Static |
                            BindingFlags.Public   | BindingFlags.NonPublic)
                            .FirstOrDefault(m =>
                                m.Name == method.Name &&
                                m.GetParameters().Select(p => p.ParameterType)
                                 .SequenceEqual(paramTypes));
                        if (candidate != null)
                        {
                            harmony.Patch(candidate,
                                transpiler: new HarmonyMethod(typeof(RelaxPatches), transpilerName));
                            Log.Info($"[{label}] ✓ 適用完了 (BaseType={baseType.Name})");
                            return 1;
                        }
                        baseType = baseType.BaseType;
                    }

                    // 試行3: アセンブリ全体から MetadataToken で宣言元を探す
                    // エラーメッセージ例:
                    // "Patch the declared method System.Void ClassName::MethodName(ParamType) instead."
                    var msg = ex.Message;
                    var declIdx = msg.IndexOf("Patch the declared method ");
                    if (declIdx >= 0)
                    {
                        // "ClassName::MethodName" を抽出
                        var rest = msg.Substring(declIdx + "Patch the declared method ".Length);
                        // 戻り値型を除いた "ClassName::MethodName(" 部分を探す
                        var colonIdx = rest.IndexOf("::");
                        if (colonIdx >= 0)
                        {
                            var classNameRaw = rest.Substring(0, colonIdx).Trim();
                            // 戻り値型が先頭に付いているので最後のスペース以降がクラス名
                            var spaceIdx = classNameRaw.LastIndexOf(' ');
                            var className = spaceIdx >= 0
                                ? classNameRaw.Substring(spaceIdx + 1)
                                : classNameRaw;

                            var parenIdx = rest.IndexOf('(', colonIdx);
                            var methodName = parenIdx >= 0
                                ? rest.Substring(colonIdx + 2, parenIdx - colonIdx - 2)
                                : rest.Substring(colonIdx + 2);

                            Log.Info($"[{label}] 宣言元検索: class={className} method={methodName}");

                            foreach (var type in SafeGetTypes(asm))
                            {
                                if (!type.Name.Equals(className, StringComparison.Ordinal)) continue;
                                var found2 = type.GetMethods(
                                    BindingFlags.Instance | BindingFlags.Static |
                                    BindingFlags.Public   | BindingFlags.NonPublic)
                                    .FirstOrDefault(m => m.Name == methodName);
                                if (found2 != null)
                                {
                                    harmony.Patch(found2,
                                        transpiler: new HarmonyMethod(typeof(RelaxPatches), transpilerName));
                                    Log.Info($"[{label}] ✓ 適用完了 (メッセージ解析)");
                                    return 1;
                                }
                            }
                        }
                    }

                    Log.Error($"[{label}] 全試行失敗");
                }
                catch (Exception ex2)
                {
                    Log.Error($"[{label}] 再試行も失敗: {ex2.Message}");
                }
                return 0;
            }
        }

        private static int ApplyPostfix(Harmony harmony, Assembly asm,
            string label, OpCode[] sig, string postfixName)
        {
            Log.Info($"[{label}] スキャン中...");
            var method = OpCodeMatcher.FindMethod(asm, sig);
            if (method == null)
            {
                Log.Warn($"[{label}] メソッドが見つかりませんでした");
                return 0;
            }
            Log.Info($"[{label}] 発見: {method.DeclaringType?.Name}.{method.Name} " +
                     $"Token=0x{method.MetadataToken:X8}");
            try
            {
                harmony.Patch(method,
                    postfix: new HarmonyMethod(typeof(RelaxPatches), postfixName));
                Log.Info($"[{label}] ✓ 適用完了");
                return 1;
            }
            catch (Exception ex)
            {
                Log.Error($"[{label}] パッチ失敗: {ex.Message}");
                try
                {
                    var baseMethod = method.GetBaseDefinition();
                    if (baseMethod != null && baseMethod != method)
                    {
                        harmony.Patch(baseMethod,
                            postfix: new HarmonyMethod(typeof(RelaxPatches), postfixName));
                        Log.Info($"[{label}] ✓ 適用完了 (BaseDefinition)");
                        return 1;
                    }
                }
                catch (Exception ex2)
                {
                    Log.Error($"[{label}] 再試行失敗: {ex2.Message}");
                }
                return 0;
            }
        }

        private static IEnumerable<Type> SafeGetTypes(Assembly asm)
        {
            try   { return asm.GetTypes(); }
            catch (ReflectionTypeLoadException e)
                  { return e.Types.Where(t => t != null); }
            catch { return Enumerable.Empty<Type>(); }
        }

        private static Assembly FindOsuAssembly()
        {
            return AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a =>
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
        }
    }
}
