using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DesktopPet;
using DesktopPet.Wpf;

namespace DeskCraft.Tests
{
    internal static class Program
    {
        private static int passed;
        private static int failed;

        private static int Main()
        {
            Run("WriteAllTextAtomic_FirstCreate_And_NoBom", TestWriteAllTextAtomicFirstCreate);
            Run("WriteAllTextAtomic_Overwrite_CreatesBackup_NoTmpLeft", TestWriteAllTextAtomicOverwrite);
            Run("Config_Normalize_And_Clone_Boundaries", TestConfigNormalizeAndClone);
            Run("McMaidSync_FavorabilityLevel_And_BondMapping", TestFavorabilityLevelAndBond);
            Run("BedrockMolang_Eval_MathAndSafety", TestMolangEval);
            Run("Controller_FormatHotkey_Combos", TestFormatHotkey);

            Console.WriteLine();
            if (failed == 0)
            {
                Console.WriteLine($"PASS ({passed}/{passed + failed})");
                return 0;
            }
            Console.WriteLine($"FAIL ({passed} passed, {failed} failed)");
            return 1;
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                passed++;
                Console.WriteLine("[PASS] " + name);
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine("[FAIL] " + name + ": " + ex.Message + " @ " + (ex.StackTrace ?? "").Split('\n')[0].Trim());
            }
        }

        private static void AssertTrue(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static void AssertEqual<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new InvalidOperationException($"{message} (expected={expected}, actual={actual})");
        }

        private static void AssertNear(double expected, double actual, double eps, string message)
        {
            if (Math.Abs(expected - actual) > eps)
                throw new InvalidOperationException($"{message} (expected={expected}, actual={actual}, eps={eps})");
        }

        private static string CreateTempDir()
        {
            string baseDir = Path.Combine(AppContext.BaseDirectory, "_tmp_tests");
            Directory.CreateDirectory(baseDir);
            string dir = Path.Combine(baseDir, "case_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void TestWriteAllTextAtomicFirstCreate()
        {
            string dir = CreateTempDir();
            try
            {
                string file = Path.Combine(dir, "sample.json");
                DesktopPetStore.WriteAllTextAtomic(file, "{\"ok\":true,\"name\":\"测试\"}");

                AssertTrue(File.Exists(file), "目标文件应被创建");
                byte[] bytes = File.ReadAllBytes(file);
                bool hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
                AssertTrue(!hasBom, "输出不应包含 UTF-8 BOM");
                AssertEqual("{\"ok\":true,\"name\":\"测试\"}", Encoding.UTF8.GetString(bytes), "内容应完全一致");
                AssertEqual(0, Directory.GetFiles(dir, "*.tmp.*").Length, "不应残留临时文件");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static void TestWriteAllTextAtomicOverwrite()
        {
            string dir = CreateTempDir();
            try
            {
                string file = Path.Combine(dir, "config.json");
                string bak = file + ".bak";
                DesktopPetStore.WriteAllTextAtomic(file, "{\"v\":1}", bak);
                DesktopPetStore.WriteAllTextAtomic(file, "{\"v\":2}", bak);

                AssertEqual("{\"v\":2}", File.ReadAllText(file, Encoding.UTF8), "目标文件应更新为最新内容");
                AssertTrue(File.Exists(bak), "覆盖写入时应生成备份文件");
                AssertEqual("{\"v\":1}", File.ReadAllText(bak, Encoding.UTF8), "备份文件应保留上一版内容");
                AssertEqual(0, Directory.GetFiles(dir, "*.tmp.*").Length, "不应残留临时文件");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static void TestConfigNormalizeAndClone()
        {
            var cfg = new DesktopPetConfig
            {
                SizePx = 9999,
                Opacity = 0.01,
                RenderResolution = 1234,
                AudioSensitivity = -5,
                FocusMinutes = 0,
                Pets = new List<PetProfile>
                {
                    new PetProfile
                    {
                        Id = "p1",
                        Name = "酒狐",
                        McMaidUuid = "uuid-1",
                        MultiPetSlots = new List<MultiPetSlotConfig>
                        {
                            new MultiPetSlotConfig { SlotKey = "1", SkinPath = "a.png", PoseOverride = "Idle" }
                        }
                    }
                }
            };

            cfg.Normalize();
            AssertEqual(1000.0, cfg.SizePx, "SizePx 上限应钳制到 1000");
            AssertEqual(0.25, cfg.Opacity, "Opacity 下限应钳制到 0.25");
            AssertEqual(768, cfg.RenderResolution, "非法分辨率应回退 768");
            AssertEqual(0.3, cfg.AudioSensitivity, "AudioSensitivity 下限应钳制到 0.3");
            AssertEqual(1, cfg.FocusMinutes, "FocusMinutes 下限应钳制到 1");

            var clone = cfg.Clone();
            clone.Pets[0].Name = "修改后";
            clone.Pets[0].MultiPetSlots[0].PoseOverride = "Wave";
            AssertEqual("酒狐", cfg.Pets[0].Name, "Clone 应对 PetProfile 深拷贝");
            AssertEqual("Idle", cfg.Pets[0].MultiPetSlots[0].PoseOverride, "Clone 应对 MultiPetSlots 深拷贝");

            var emptyPetsCfg = new DesktopPetConfig { Pets = null };
            emptyPetsCfg.Normalize();
            AssertTrue(emptyPetsCfg.Pets != null && emptyPetsCfg.Pets.Count >= 1, "空 Pets 列表应自动补齐默认桌宠");
        }

        private static void TestFavorabilityLevelAndBond()
        {
            AssertEqual(0, McMaidSyncService.ComputeFavorabilityLevel(-10), "负好感等级");
            AssertEqual(0, McMaidSyncService.ComputeFavorabilityLevel(0), "0 好感等级");
            AssertEqual(0, McMaidSyncService.ComputeFavorabilityLevel(63), "63 好感等级");
            AssertEqual(1, McMaidSyncService.ComputeFavorabilityLevel(64), "64 好感等级");
            AssertEqual(1, McMaidSyncService.ComputeFavorabilityLevel(191), "191 好感等级");
            AssertEqual(2, McMaidSyncService.ComputeFavorabilityLevel(192), "192 好感等级");
            AssertEqual(2, McMaidSyncService.ComputeFavorabilityLevel(383), "383 好感等级");
            AssertEqual(3, McMaidSyncService.ComputeFavorabilityLevel(384), "384 好感等级");
            AssertEqual(3, McMaidSyncService.ComputeFavorabilityLevel(999), "超上限好感等级");

            AssertNear(0.0, McMaidSyncService.MapFavorabilityToDesktopBond(0), 1e-4, "0 好感映射");
            AssertTrue(McMaidSyncService.MapFavorabilityToDesktopBond(384) > McMaidSyncService.MapFavorabilityToDesktopBond(64), "高好感应映射为更高桌面羁绊");
        }

        private static void TestMolangEval()
        {
            AssertNear(7.0, BedrockAnimationPlayer.EvalMolang("1 + 2 * 3", 0f), 1e-4, "四则优先级");
            AssertNear(9.0, BedrockAnimationPlayer.EvalMolang("(1 + 2) * 3", 0f), 1e-4, "括号优先级");
            AssertNear(5.0, BedrockAnimationPlayer.EvalMolang("math.abs(-5)", 0f), 1e-4, "math.abs");
            AssertNear(1.0, BedrockAnimationPlayer.EvalMolang("math.cos(0)", 0f), 1e-4, "math.cos");
            AssertNear(0.0, BedrockAnimationPlayer.EvalMolang("math.sin(0)", 0f), 1e-4, "math.sin");
            AssertNear(6.0, BedrockAnimationPlayer.EvalMolang("query.anim_time * 2", 3f), 1e-4, "query.anim_time");
            AssertNear(6.0, BedrockAnimationPlayer.EvalMolang("q.anim_time * 2", 3f), 1e-4, "q.anim_time");
            AssertNear(0.0, BedrockAnimationPlayer.EvalMolang("10 / 0", 0f), 1e-4, "除零应安全返回 0");
            AssertNear(0.0, BedrockAnimationPlayer.EvalMolang("invalid(((expr", 0f), 1e-4, "非法表达式应安全返回 0");
        }

        private static void TestFormatHotkey()
        {
            // MOD_CONTROL(2) | MOD_ALT(1) = 3, VK_P = 0x50
            AssertEqual("Ctrl+Alt+P", DesktopPetController.FormatHotkey(0x0003, 0x50), "Ctrl+Alt+P");
            AssertEqual("Shift+H", DesktopPetController.FormatHotkey(0x0004, 0x48), "Shift+H");
        }
    }
}
