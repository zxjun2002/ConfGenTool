using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Yuki.ConfGenTool.Editor
{
    [Serializable]
    internal sealed class ConfGenSettings
    {
        public const string DefaultInputDir = "Configs";
        public const string DefaultCodeDir = "Assets/ConfigData";
        public const string DefaultBytesDir = "Assets/ConfigData/Configs";
        public const string ClientSide = "C";

        private const string SettingsRelativePath = "ProjectSettings/YukiConfGenSettings.json";

        // 兼容旧版 EditorPrefs 键，首次迁移用
        private const string LegacyPrefInputDir = "Yuki.ConfGen.InputDir";
        private const string LegacyPrefCodeDir = "Yuki.ConfGen.CodeDir";
        private const string LegacyPrefBytesDir = "Yuki.ConfGen.BytesDir";

        public string inputDir = DefaultInputDir;
        public string codeDir = DefaultCodeDir;
        public string bytesDir = DefaultBytesDir;

        public static string ProjectRoot =>
            Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

        public static string SettingsFilePath =>
            Path.Combine(ProjectRoot, SettingsRelativePath);

        public static string SettingsDisplayPath => SettingsRelativePath;

        public static ConfGenSettings Load()
        {
            string filePath = SettingsFilePath;
            if (File.Exists(filePath))
            {
                try
                {
                    string json = File.ReadAllText(filePath);
                    var loaded = JsonUtility.FromJson<ConfGenSettings>(json);
                    if (loaded != null)
                    {
                        loaded.Sanitize();
                        return loaded;
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[ConfGen] 读取配置文件失败，将使用默认配置：{ex.Message}");
                }
            }

            var settings = new ConfGenSettings();
            if (EditorPrefs.HasKey(LegacyPrefInputDir) ||
                EditorPrefs.HasKey(LegacyPrefCodeDir) ||
                EditorPrefs.HasKey(LegacyPrefBytesDir))
            {
                settings.inputDir = EditorPrefs.GetString(LegacyPrefInputDir, DefaultInputDir);
                settings.codeDir = EditorPrefs.GetString(LegacyPrefCodeDir, DefaultCodeDir);
                settings.bytesDir = EditorPrefs.GetString(LegacyPrefBytesDir, DefaultBytesDir);
                settings.Sanitize();
                settings.Save();
            }

            return settings;
        }

        public void Save()
        {
            string filePath = SettingsFilePath;
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var snapshot = new ConfGenSettings
            {
                inputDir = NormalizePathString(inputDir),
                codeDir = NormalizePathString(codeDir),
                bytesDir = NormalizePathString(bytesDir)
            };

            string json = JsonUtility.ToJson(snapshot, true) + "\n";
            File.WriteAllText(filePath, json, new System.Text.UTF8Encoding(false));
        }

        public void ResetDefaults()
        {
            inputDir = DefaultInputDir;
            codeDir = DefaultCodeDir;
            bytesDir = DefaultBytesDir;
            Save();
        }

        public void Sanitize()
        {
            inputDir = NormalizePathString(inputDir);
            codeDir = NormalizePathString(codeDir);
            bytesDir = NormalizePathString(bytesDir);
        }

        public string ResolveInputDir() => ResolveFullPath(inputDir);
        public string ResolveCodeDir() => ResolveFullPath(codeDir);
        public string ResolveBytesDir() => ResolveFullPath(bytesDir);

        public string GetConfDataCsPath() => Path.Combine(ResolveCodeDir(), "ConfData.cs");
        public string GetRacastSetDir() => Path.Combine(ResolveCodeDir(), "RacastSet");
        public string GetConfDataBytesPath() => Path.Combine(ResolveBytesDir(), "ConfData.bytes");

        public string GetDisplayConfDataCsPath() => CombineDisplayPath(codeDir, "ConfData.cs");
        public string GetDisplayRacastSetDir() => CombineDisplayPath(codeDir, "RacastSet");
        public string GetDisplayConfDataBytesPath() => CombineDisplayPath(bytesDir, "ConfData.bytes");

        public bool Validate(out string error)
        {
            if (string.IsNullOrWhiteSpace(inputDir))
            {
                error = "配置表目录 (Input) 不能为空，请前往 Setting 页面配置。";
                return false;
            }

            string fullInput = ResolveInputDir();
            if (!Directory.Exists(fullInput))
            {
                error = $"配置表目录不存在：{fullInput}";
                return false;
            }

            if (string.IsNullOrWhiteSpace(codeDir))
            {
                error = "代码输出目录 (Code) 不能为空，请前往 Setting 页面配置。";
                return false;
            }

            if (string.IsNullOrWhiteSpace(bytesDir))
            {
                error = "二进制输出目录 (Bytes) 不能为空，请前往 Setting 页面配置。";
                return false;
            }

            error = null;
            return true;
        }

        public ConfGenScanSummary CollectScanSummary()
        {
            var summary = new ConfGenScanSummary();
            string fullInput = ResolveInputDir();
            if (string.IsNullOrEmpty(fullInput) || !Directory.Exists(fullInput))
            {
                summary.InputExists = false;
                return summary;
            }

            summary.InputExists = true;
            var tableFiles = new List<string>();
            tableFiles.AddRange(Directory.GetFiles(fullInput, "*.csv", SearchOption.AllDirectories));
            tableFiles.AddRange(Directory.GetFiles(fullInput, "*.xlsx", SearchOption.AllDirectories));
            tableFiles.AddRange(Directory.GetFiles(fullInput, "*.xls", SearchOption.AllDirectories));

            foreach (string file in tableFiles)
            {
                string fileName = Path.GetFileName(file);
                if (fileName.StartsWith("~$", StringComparison.Ordinal))
                    continue;

                summary.TableCount++;
                string schemaPath = file + ".schema.json";
                if (File.Exists(schemaPath))
                {
                    summary.SchemaCount++;
                }
                else
                {
                    summary.MissingSchemas.Add(ToProjectOrRelativePath(file, fullInput));
                }
            }

            return summary;
        }

        public static string NormalizeToProjectRelative(string selectedPath)
        {
            if (string.IsNullOrWhiteSpace(selectedPath))
                return string.Empty;

            string root = ProjectRoot;
            string full = Path.GetFullPath(selectedPath);
            if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                string rel = full.Substring(root.Length)
                    .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return rel.Replace('\\', '/');
            }

            return full.Replace('\\', '/');
        }

        public static string ResolveFullPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return string.Empty;

            string trimmed = path.Trim();
            if (Path.IsPathRooted(trimmed))
                return Path.GetFullPath(trimmed);

            return Path.GetFullPath(Path.Combine(ProjectRoot, trimmed));
        }

        private static string NormalizePathString(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;
            return value.Trim().Replace('\\', '/').TrimEnd('/');
        }

        private static string CombineDisplayPath(string dir, string child)
        {
            string normalized = NormalizePathString(dir);
            return string.IsNullOrEmpty(normalized) ? child : normalized + "/" + child;
        }

        private static string ToProjectOrRelativePath(string fullPath, string baseDir)
        {
            if (fullPath.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase))
            {
                return fullPath.Substring(baseDir.Length)
                    .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .Replace('\\', '/');
            }

            return fullPath.Replace('\\', '/');
        }
    }

    internal sealed class ConfGenScanSummary
    {
        public bool InputExists;
        public int TableCount;
        public int SchemaCount;
        public readonly List<string> MissingSchemas = new List<string>();
    }
}
