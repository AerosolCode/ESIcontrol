using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace ESIcontrol.Tests
{
    /// <summary>テストの印。public static void で引数なしのメソッドに付ける。</summary>
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class TestAttribute : Attribute { }

    internal static class Assert
    {
        public static void True(bool condition, string message)
        {
            if (!condition) throw new Exception("条件が成り立たない: " + message);
        }

        public static void Equal<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new Exception($"{message}: 期待 [{expected}]、実際 [{actual}]");
        }

        public static void Near(double expected, double actual, double tolerance, string message)
        {
            if (double.IsNaN(actual) || Math.Abs(expected - actual) > tolerance)
                throw new Exception($"{message}: 期待 {expected}、実際 {actual}（許容 {tolerance}）");
        }

        public static void Sequence(IList<string> expected, IList<string> actual, string message)
        {
            int n = Math.Max(expected.Count, actual.Count);
            for (int i = 0; i < n; i++)
            {
                string e = i < expected.Count ? expected[i] : "(なし)";
                string a = i < actual.Count ? actual[i] : "(なし)";
                if (e != a)
                    throw new Exception(
                        $"{message}: {i + 1} 番目が違う。期待 [{e}]、実際 [{a}]\n" +
                        "  期待: " + string.Join(" | ", expected) + "\n" +
                        "  実際: " + string.Join(" | ", actual));
            }
        }

        public static T Throws<T>(Action action, string message) where T : Exception
        {
            try { action(); }
            catch (T ex) { return ex; }
            catch (Exception ex) { throw new Exception($"{message}: 期待した例外 {typeof(T).Name} でなく {ex.GetType().Name}: {ex.Message}"); }
            throw new Exception($"{message}: 例外が出なかった");
        }
    }

    internal static class TestRunner
    {
        private static int Main(string[] args)
        {
            // 画面の部品を作ってもメッセージループ用の同期コンテキストを入れない（テストでは await が止まるため）。
            System.Windows.Forms.WindowsFormsSynchronizationContext.AutoInstall = false;

            // 共有フォルダー（Config・Camera・DMA・Logs）は一時フォルダーに作る。実験 PC の場所には触れない。
            string root = Path.Combine(Path.GetTempPath(), "ESIcontrolTests_" + System.Diagnostics.Process.GetCurrentProcess().Id);
            Environment.SetEnvironmentVariable("ESI_SUITE_ROOT", root);
            Directory.CreateDirectory(root);

            string filter = args.Length > 0 ? args[0] : null;
            var tests = typeof(TestRunner).Assembly.GetTypes()
                .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
                .Where(m => m.GetCustomAttribute<TestAttribute>() != null)
                .Where(m => filter == null || (m.DeclaringType.Name + "." + m.Name).Contains(filter))
                .OrderBy(m => m.DeclaringType.Name).ThenBy(m => m.Name)
                .ToList();

            int failed = 0;
            foreach (MethodInfo m in tests)
            {
                string name = m.DeclaringType.Name + "." + m.Name;
                try
                {
                    m.Invoke(null, null);
                    Console.WriteLine("PASS  " + name);
                }
                catch (TargetInvocationException ex)
                {
                    failed++;
                    Console.WriteLine("FAIL  " + name + "\n      " + ex.InnerException?.Message);
                }
            }

            Console.WriteLine($"\n{tests.Count - failed} / {tests.Count} 件成功");
            return failed == 0 ? 0 : 1;
        }
    }
}
