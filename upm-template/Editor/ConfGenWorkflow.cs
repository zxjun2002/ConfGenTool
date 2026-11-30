using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Yuki.ConfGenTool.Editor
{
    [InitializeOnLoad]
    public static class ConfGenUnityBridge
    {
        static ConfGenUnityBridge()
        {
            BindLogger();
            ConfGenWorkflow.EnsureSubscribed();
        }

        public static void BindLogger()
        {
            global::ConfGen.OnLog = msg => Debug.Log(msg);
            global::ConfGen.OnWarn = msg => Debug.LogWarning(msg);
            global::ConfGen.OnError = msg => Debug.LogError(msg);
        }
    }

    internal static class ConfGenWorkflow
    {
        private const string PendingKey = "Yuki.ConfGen.Workflow.Pending";
        private const string InputDirKey = "Yuki.ConfGen.Workflow.InputDir";
        private const string OutCsKey = "Yuki.ConfGen.Workflow.OutCs";
        private const string OutBytesKey = "Yuki.ConfGen.Workflow.OutBytes";
        private const string StartTicksKey = "Yuki.ConfGen.Workflow.StartTicks";
        private const string TokenKey = "Yuki.ConfGen.Workflow.Token";
        private const string StatusKey = "Yuki.ConfGen.Workflow.Status";
        private const string HasErrorKey = "Yuki.ConfGen.Workflow.HasError";
        private const string LastCodePathKey = "Yuki.ConfGen.Workflow.LastCodePath";
        private const string LastBytesPathKey = "Yuki.ConfGen.Workflow.LastBytesPath";
        private const string LastTimeKey = "Yuki.ConfGen.Workflow.LastTime";

        private const double FallbackCompileGraceSeconds = 1.5;

        // 仅存在于当前 AppDomain 内存中，域重载后自动清空，用于准确判断是否已完成重编译
        private static string _sameDomainToken;
        private static double _pendingQueuedAt;
        private static bool _subscribed;

        public static bool IsPendingBinary => SessionState.GetBool(PendingKey, false);
        public static bool IsBusy => IsPendingBinary || EditorApplication.isCompiling || EditorApplication.isUpdating;
        public static string Status => SessionState.GetString(StatusKey, string.Empty);
        public static bool HasError => SessionState.GetBool(HasErrorKey, false);
        public static string LastCodePath => SessionState.GetString(LastCodePathKey, string.Empty);
        public static string LastBytesPath => SessionState.GetString(LastBytesPathKey, string.Empty);
        public static string LastUpdatedTime => SessionState.GetString(LastTimeKey, string.Empty);

        public static void EnsureSubscribed()
        {
            if (_subscribed) return;
            _subscribed = true;
            EditorApplication.update += Tick;
        }

        public static void StartGenerateAll(ConfGenSettings settings)
        {
            EnsureSubscribed();
            ConfGenUnityBridge.BindLogger();

            if (!settings.Validate(out string error))
            {
                SetResult(error, true, string.Empty, string.Empty);
                return;
            }

            long startTicks = DateTime.UtcNow.Ticks;
            string inputDir = settings.ResolveInputDir();
            string outCs = settings.GetConfDataCsPath();
            string outRacast = settings.GetRacastSetDir();
            string outBytes = settings.GetConfDataBytesPath();

            string previousCs = File.Exists(outCs) ? File.ReadAllText(outCs, Encoding.UTF8) : null;

            try
            {
                EditorUtility.DisplayProgressBar("Yuki ConfGen", "正在生成 C# 代码与 RacastSet…", 0.35f);
                global::ConfGen.GenerateCode(inputDir, outCs, outRacast, ConfGenSettings.ClientSide);

                string currentCs = File.Exists(outCs) ? File.ReadAllText(outCs, Encoding.UTF8) : null;
                bool csChanged = !string.Equals(previousCs, currentCs, StringComparison.Ordinal);

                if (!csChanged && HasConfDataType())
                {
                    EditorUtility.DisplayProgressBar("Yuki ConfGen", "表结构未变化，正在导出 ConfData.bytes…", 0.75f);
                    global::ConfGen.BuildBinary(inputDir, outBytes);
                    AssetDatabase.Refresh();

                    double seconds = TimeSpan.FromTicks(DateTime.UtcNow.Ticks - startTicks).TotalSeconds;
                    SetResult($"一键生成完成（代码未变动，已直接导出二进制，耗时 {seconds:F1}s）。", false, outCs, outBytes);
                    Debug.Log($"[ConfGen] 一键生成完成（耗时 {seconds:F1}s）。");
                    return;
                }

                string token = Guid.NewGuid().ToString("N");
                _sameDomainToken = token;
                _pendingQueuedAt = EditorApplication.timeSinceStartup;

                SessionState.SetBool(PendingKey, true);
                SessionState.SetString(InputDirKey, inputDir);
                SessionState.SetString(OutCsKey, outCs);
                SessionState.SetString(OutBytesKey, outBytes);
                SessionState.SetString(StartTicksKey, startTicks.ToString());
                SessionState.SetString(TokenKey, token);

                SetResult("已生成 C# 代码，正在等待 Unity 编译完成后自动导出 ConfData.bytes…", false, outCs, string.Empty);
                AssetDatabase.Refresh();
            }
            catch (Exception ex)
            {
                ClearPending();
                SetResult($"生成 C# 代码失败：{ex.Message}", true, string.Empty, string.Empty);
                Debug.LogException(ex);
            }
            finally
            {
                if (!IsPendingBinary)
                    EditorUtility.ClearProgressBar();
            }
        }

        public static void RunGenerateCodeOnly(ConfGenSettings settings)
        {
            ConfGenUnityBridge.BindLogger();

            if (!settings.Validate(out string error))
            {
                SetResult(error, true, string.Empty, string.Empty);
                return;
            }

            ClearPending();
            long startTicks = DateTime.UtcNow.Ticks;
            string inputDir = settings.ResolveInputDir();
            string outCs = settings.GetConfDataCsPath();
            string outRacast = settings.GetRacastSetDir();

            try
            {
                EditorUtility.DisplayProgressBar("Yuki ConfGen", "正在生成 C# 代码与 RacastSet…", 0.5f);
                global::ConfGen.GenerateCode(inputDir, outCs, outRacast, ConfGenSettings.ClientSide);
                AssetDatabase.Refresh();

                double seconds = TimeSpan.FromTicks(DateTime.UtcNow.Ticks - startTicks).TotalSeconds;
                SetResult($"C# 代码生成完成（耗时 {seconds:F1}s）。若修改了表结构，请待编译完成后再导出 .bytes。", false, outCs, LastBytesPath);
                Debug.Log($"[ConfGen] 代码生成完成（耗时 {seconds:F1}s）。");
            }
            catch (Exception ex)
            {
                SetResult($"生成 C# 代码失败：{ex.Message}", true, string.Empty, string.Empty);
                Debug.LogException(ex);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        public static void RunBuildBinaryOnly(ConfGenSettings settings)
        {
            ConfGenUnityBridge.BindLogger();

            if (!settings.Validate(out string error))
            {
                SetResult(error, true, string.Empty, string.Empty);
                return;
            }

            ClearPending();
            long startTicks = DateTime.UtcNow.Ticks;
            string inputDir = settings.ResolveInputDir();
            string outBytes = settings.GetConfDataBytesPath();

            try
            {
                EditorUtility.DisplayProgressBar("Yuki ConfGen", "正在导出 ConfData.bytes…", 0.6f);
                global::ConfGen.BuildBinary(inputDir, outBytes);
                AssetDatabase.Refresh();

                double seconds = TimeSpan.FromTicks(DateTime.UtcNow.Ticks - startTicks).TotalSeconds;
                SetResult($"二进制数据导出完成（耗时 {seconds:F1}s）。", false, LastCodePath, outBytes);
                Debug.Log($"[ConfGen] 二进制导出完成（耗时 {seconds:F1}s）。");
            }
            catch (Exception ex)
            {
                SetResult($"导出二进制失败：{ex.Message}", true, LastCodePath, string.Empty);
                Debug.LogException(ex);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        public static void CancelPending()
        {
            ClearPending();
            EditorUtility.ClearProgressBar();
            SetResult("已取消待执行的二进制导出任务。", false, LastCodePath, LastBytesPath);
        }

        private static void Tick()
        {
            if (!IsPendingBinary) return;

            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorUtility.DisplayProgressBar("Yuki ConfGen", "等待 Unity 脚本编译完成后自动导出 .bytes…", 0.65f);
                return;
            }

            if (EditorUtility.scriptCompilationFailed)
            {
                ClearPending();
                EditorUtility.ClearProgressBar();
                SetResult("脚本编译失败，已取消自动导出 .bytes，请先修复 Console 中的编译错误。", true, LastCodePath, string.Empty);
                return;
            }

            string token = SessionState.GetString(TokenKey, string.Empty);
            bool domainReloaded = !string.Equals(_sameDomainToken, token, StringComparison.Ordinal);
            if (!domainReloaded && (EditorApplication.timeSinceStartup - _pendingQueuedAt) < FallbackCompileGraceSeconds)
            {
                // 给 Unity 一小段窗口启动编译，避免在编译开始前抢跑序列化旧类型
                return;
            }

            string inputDir = SessionState.GetString(InputDirKey, string.Empty);
            string outCs = SessionState.GetString(OutCsKey, string.Empty);
            string outBytes = SessionState.GetString(OutBytesKey, string.Empty);
            long.TryParse(SessionState.GetString(StartTicksKey, "0"), out long startTicks);

            ClearPending();

            try
            {
                ConfGenUnityBridge.BindLogger();
                EditorUtility.DisplayProgressBar("Yuki ConfGen", "编译完成，正在导出 ConfData.bytes…", 0.85f);
                global::ConfGen.BuildBinary(inputDir, outBytes);
                AssetDatabase.Refresh();

                string elapsed = startTicks > 0
                    ? $"（总耗时 {TimeSpan.FromTicks(DateTime.UtcNow.Ticks - startTicks).TotalSeconds:F1}s）"
                    : string.Empty;
                SetResult($"一键生成完成：C# 代码与 ConfData.bytes 已更新{elapsed}。", false, outCs, outBytes);
                Debug.Log($"[ConfGen] 一键生成完成{elapsed}。");
            }
            catch (Exception ex)
            {
                SetResult($"自动导出二进制失败：{ex.Message}", true, outCs, string.Empty);
                Debug.LogException(ex);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        private static void ClearPending()
        {
            _sameDomainToken = null;
            SessionState.EraseBool(PendingKey);
            SessionState.EraseString(InputDirKey);
            SessionState.EraseString(OutCsKey);
            SessionState.EraseString(OutBytesKey);
            SessionState.EraseString(StartTicksKey);
            SessionState.EraseString(TokenKey);
        }

        private static void SetResult(string message, bool hasError, string codePath, string bytesPath)
        {
            SessionState.SetString(StatusKey, message ?? string.Empty);
            SessionState.SetBool(HasErrorKey, hasError);
            SessionState.SetString(LastCodePathKey, codePath ?? string.Empty);
            SessionState.SetString(LastBytesPathKey, bytesPath ?? string.Empty);
            SessionState.SetString(LastTimeKey, DateTime.Now.ToString("HH:mm:ss"));
        }

        private static bool HasConfDataType()
        {
            return AppDomain.CurrentDomain
                .GetAssemblies()
                .SelectMany(SafeGetTypes)
                .Any(t => t != null && t.Name == "ConfData");
        }

        private static Type[] SafeGetTypes(Assembly asm)
        {
            try { return asm.GetTypes(); }
            catch { return Array.Empty<Type>(); }
        }
    }
}
