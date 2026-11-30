using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Yuki.ConfGenTool.Editor
{
    public sealed class ConfGenEditorWindow : EditorWindow
    {
        private static readonly string[] ActionModeLabels = { "一键生成", "单步工具" };

        private enum NavPage
        {
            Generate = 0,
            Setting = 1
        }

        [SerializeField] private int _navPage;
        [SerializeField] private int _actionMode;

        private ConfGenSettings _settings;
        private ConfGenScanSummary _scanSummary;
        private Vector2 _generateScroll;
        private Vector2 _settingScroll;

        private GUIStyle _sidebarItemStyle;
        private GUIStyle _sidebarItemSelectedStyle;
        private GUIStyle _sectionHeaderStyle;
        private GUIStyle _subHeaderStyle;
        private GUIStyle _badgeStyle;
        private GUIStyle _wrappedMiniLabelStyle;

        [MenuItem("Tools/Yuki ConfGen/Config Generator")]
        public static void ShowWindow()
        {
            var win = GetWindow<ConfGenEditorWindow>("Yuki ConfGen");
            win.minSize = new Vector2(680f, 440f);
            win.Show();
        }

        private void OnEnable()
        {
            ConfGenUnityBridge.BindLogger();
            ConfGenWorkflow.EnsureSubscribed();
            _settings = ConfGenSettings.Load();
            RefreshScanSummary();
        }

        private void OnFocus()
        {
            if (_settings != null)
                RefreshScanSummary();
        }

        private void OnInspectorUpdate() => Repaint();

        private void OnGUI()
        {
            if (_settings == null)
            {
                _settings = ConfGenSettings.Load();
                RefreshScanSummary();
            }

            EnsureStyles();
            bool busy = ConfGenWorkflow.IsBusy;

            using (new EditorGUILayout.HorizontalScope(GUILayout.ExpandHeight(true)))
            {
                DrawSidebar(busy);
                DrawVerticalDivider();
                using (new EditorGUILayout.VerticalScope(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)))
                {
                    if ((NavPage)_navPage == NavPage.Generate)
                        DrawGeneratePage(busy);
                    else
                        DrawSettingPage(busy);
                }
            }
        }

        private void DrawSidebar(bool busy)
        {
            Rect sidebarRect = EditorGUILayout.BeginVertical(GUILayout.Width(160f), GUILayout.ExpandHeight(true));
            Color bg = EditorGUIUtility.isProSkin ? new Color(0.18f, 0.18f, 0.18f) : new Color(0.84f, 0.84f, 0.84f);
            EditorGUI.DrawRect(sidebarRect, bg);

            EditorGUILayout.Space(6f);
            DrawNavButton(NavPage.Generate, " Generate", "d_Prefab Icon", "Prefab Icon");
            DrawNavButton(NavPage.Setting, " Setting", "d_Settings", "Settings");

            GUILayout.FlexibleSpace();

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("当前目标", EditorStyles.miniBoldLabel);
                EditorGUILayout.LabelField("客户端 (C)", _badgeStyle);

                if (_scanSummary != null && _scanSummary.InputExists)
                {
                    EditorGUILayout.LabelField($"配置表：{_scanSummary.TableCount} 张", EditorStyles.miniLabel);
                    EditorGUILayout.LabelField($"Schema：{_scanSummary.SchemaCount} 份", EditorStyles.miniLabel);
                }
                else
                {
                    EditorGUILayout.LabelField("配置表：目录未找到", EditorStyles.miniLabel);
                }

                EditorGUILayout.LabelField(
                    busy ? "状态：生成/编译中…" : "状态：就绪",
                    busy ? EditorStyles.miniBoldLabel : EditorStyles.miniLabel);
            }

            EditorGUILayout.Space(6f);
            EditorGUILayout.EndVertical();
        }

        private void DrawNavButton(NavPage page, string title, params string[] iconNames)
        {
            bool selected = (NavPage)_navPage == page;
            Texture icon = null;
            foreach (string iconName in iconNames)
            {
                icon = EditorGUIUtility.FindTexture(iconName);
                if (icon != null) break;
            }

            var content = icon != null ? new GUIContent(title, icon) : new GUIContent(title);
            var style = selected ? _sidebarItemSelectedStyle : _sidebarItemStyle;
            Rect rect = GUILayoutUtility.GetRect(content, style, GUILayout.Height(30f), GUILayout.ExpandWidth(true));
            if (selected)
            {
                Color accent = EditorGUIUtility.isProSkin
                    ? new Color(0.24f, 0.42f, 0.65f, 0.9f)
                    : new Color(0.24f, 0.49f, 0.91f, 0.85f);
                EditorGUI.DrawRect(rect, accent);
            }

            if (GUI.Button(rect, content, style))
            {
                _navPage = (int)page;
                RefreshScanSummary();
            }
        }

        private void DrawGeneratePage(bool busy)
        {
            bool valid = _settings.Validate(out string validationError);

            _generateScroll = EditorGUILayout.BeginScrollView(_generateScroll);
            EditorGUILayout.Space(8f);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(12f);
                using (new EditorGUILayout.VerticalScope())
                {
                    DrawOverviewSection(valid, validationError);
                    EditorGUILayout.Space(10f);
                    DrawScanSummarySection();
                    EditorGUILayout.Space(10f);
                    DrawActionSection(valid, busy);
                    DrawResultSection();
                    EditorGUILayout.Space(14f);
                }
                GUILayout.Space(12f);
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawOverviewSection(bool valid, string validationError)
        {
            DrawSectionHeader("当前配置概览");

            DrawSelectablePath("配置表目录", _settings.inputDir);
            DrawSelectablePath("代码输出目录", _settings.codeDir);
            DrawSelectablePath("二进制输出目录", _settings.bytesDir);

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("导出规则", "客户端（C / ALL / 未配置，跳过 S / NONE）");
                if (GUILayout.Button("修改设置…", GUILayout.Width(84f)))
                    _navPage = (int)NavPage.Setting;
            }

            if (!valid)
            {
                EditorGUILayout.Space(4f);
                EditorGUILayout.HelpBox(validationError, MessageType.Error);
            }
        }

        private void DrawScanSummarySection()
        {
            DrawSectionHeader("配置表扫描状态");

            using (new EditorGUILayout.HorizontalScope())
            {
                if (_scanSummary == null || !_scanSummary.InputExists)
                {
                    EditorGUILayout.LabelField("扫描结果", "未找到配置表目录");
                }
                else
                {
                    EditorGUILayout.LabelField(
                        "扫描结果",
                        $"共发现 {_scanSummary.TableCount} 张表（.csv / .xlsx / .xls），已匹配 {_scanSummary.SchemaCount} 份 Schema");
                }

                if (GUILayout.Button("刷新", GUILayout.Width(64f)))
                    RefreshScanSummary();
            }

            if (_scanSummary != null && _scanSummary.InputExists)
            {
                if (_scanSummary.TableCount == 0)
                {
                    EditorGUILayout.HelpBox("当前配置表目录下未发现 .csv / .xlsx / .xls 文件。", MessageType.Warning);
                }
                else if (_scanSummary.MissingSchemas.Count > 0)
                {
                    const int maxPreview = 5;
                    string preview = string.Join("\n", _scanSummary.MissingSchemas.Take(maxPreview).Select(p => "  • " + p));
                    if (_scanSummary.MissingSchemas.Count > maxPreview)
                        preview += $"\n  … 等共 {_scanSummary.MissingSchemas.Count} 张表缺少对应 .schema.json";

                    EditorGUILayout.HelpBox(
                        $"以下表缺少 .schema.json，生成时将被自动跳过：\n{preview}",
                        MessageType.Warning);
                }
            }
        }

        private void DrawActionSection(bool valid, bool busy)
        {
            DrawSectionHeader("配置表生成");

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel("执行方式");
                _actionMode = GUILayout.Toolbar(_actionMode, ActionModeLabels, GUILayout.Height(24f));
            }

            EditorGUILayout.Space(6f);

            if (_actionMode == 0)
            {
                EditorGUILayout.LabelField(
                    "流程：扫描配置表与 Schema → 生成 ConfData.cs 与 RacastSet → 若表结构有变动则待编译完成后自动导出 ConfData.bytes",
                    _wrappedMiniLabelStyle);
                EditorGUILayout.Space(6f);

                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(!valid || busy))
                    {
                        if (GUILayout.Button("一键生成配置表（代码 + 二进制）", GUILayout.Height(34f)))
                        {
                            ConfGenWorkflow.StartGenerateAll(_settings);
                            RefreshScanSummary();
                        }
                    }

                    if (ConfGenWorkflow.IsPendingBinary)
                    {
                        if (GUILayout.Button("取消等待", GUILayout.Width(84f), GUILayout.Height(34f)))
                            ConfGenWorkflow.CancelPending();
                    }
                }
            }
            else
            {
                using (new EditorGUI.DisabledScope(!valid || busy))
                {
                    if (GUILayout.Button("1. 仅生成 C# 代码（ConfData.cs / RacastSet）", GUILayout.Height(28f)))
                    {
                        ConfGenWorkflow.RunGenerateCodeOnly(_settings);
                        RefreshScanSummary();
                    }

                    EditorGUILayout.Space(2f);

                    if (GUILayout.Button("2. 仅导出二进制数据（ConfData.bytes）", GUILayout.Height(28f)))
                    {
                        ConfGenWorkflow.RunBuildBinaryOnly(_settings);
                        RefreshScanSummary();
                    }
                }

                EditorGUILayout.Space(4f);
                EditorGUILayout.LabelField(
                    "提示：仅修改表内数值未改表结构时，可直接点击第 2 步导出 .bytes；修改表结构后请先执行第 1 步并等待 Unity 编译完成。",
                    _wrappedMiniLabelStyle);
            }
        }

        private static void DrawResultSection()
        {
            string status = ConfGenWorkflow.Status;
            if (string.IsNullOrEmpty(status)) return;

            EditorGUILayout.Space(12f);
            string time = ConfGenWorkflow.LastUpdatedTime;
            string prefix = string.IsNullOrEmpty(time) ? string.Empty : $"[{time}] ";
            EditorGUILayout.HelpBox(prefix + status, ConfGenWorkflow.HasError ? MessageType.Error : MessageType.Info);

            string codePath = ConfGenWorkflow.LastCodePath;
            string bytesPath = ConfGenWorkflow.LastBytesPath;
            bool hasCode = !string.IsNullOrEmpty(codePath) && File.Exists(codePath);
            bool hasBytes = !string.IsNullOrEmpty(bytesPath) && File.Exists(bytesPath);

            if (hasCode)
                DrawSelectablePath("最近代码产物", ConfGenSettings.NormalizeToProjectRelative(codePath));
            if (hasBytes)
                DrawSelectablePath("最近二进制产物", ConfGenSettings.NormalizeToProjectRelative(bytesPath));

            if (hasCode || hasBytes)
            {
                EditorGUILayout.Space(2f);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (hasCode && GUILayout.Button("打开代码目录", GUILayout.Width(116f)))
                        EditorUtility.RevealInFinder(codePath);
                    if (hasBytes && GUILayout.Button("打开二进制目录", GUILayout.Width(124f)))
                        EditorUtility.RevealInFinder(bytesPath);
                }
            }
        }

        private void DrawSettingPage(bool busy)
        {
            _settingScroll = EditorGUILayout.BeginScrollView(_settingScroll);
            EditorGUILayout.Space(8f);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(12f);
                using (new EditorGUILayout.VerticalScope())
                using (new EditorGUI.DisabledScope(busy))
                {
                    DrawSectionHeader("路径配置");

                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        EditorGUI.BeginChangeCheck();
                        _settings.inputDir = DrawFolderField("配置表目录 (Input)", _settings.inputDir, "选择配置表根目录");
                        _settings.codeDir = DrawFolderField("代码输出目录 (Code)", _settings.codeDir, "选择 C# 代码输出目录");
                        _settings.bytesDir = DrawFolderField("二进制输出目录 (Bytes)", _settings.bytesDir, "选择 .bytes 输出目录");
                        if (EditorGUI.EndChangeCheck())
                        {
                            _settings.Save();
                            RefreshScanSummary();
                        }

                        EditorGUILayout.Space(8f);
                        DrawSubHeader("产物路径实时预览");

                        if (!_settings.Validate(out string error))
                        {
                            EditorGUILayout.HelpBox(error, MessageType.Error);
                        }
                        else
                        {
                            DrawSelectablePath("ConfData.cs", _settings.GetDisplayConfDataCsPath());
                            DrawSelectablePath("RacastSet 目录", _settings.GetDisplayRacastSetDir());
                            DrawSelectablePath("ConfData.bytes", _settings.GetDisplayConfDataBytesPath());
                        }
                    }

                    EditorGUILayout.Space(10f);
                    DrawSectionHeader("导出规则");
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        EditorGUILayout.LabelField("导出目标端", "客户端 (C)");
                        EditorGUILayout.LabelField(
                            "过滤说明：自动导出 cs_type 为 C、ALL 以及未配置 cs_type 的表与列；明确标注为 S 或 NONE 的表/列会被跳过。",
                            _wrappedMiniLabelStyle);
                    }

                    EditorGUILayout.Space(10f);
                    DrawSectionHeader("配置文件");
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        DrawSelectablePath("配置文件路径", ConfGenSettings.SettingsDisplayPath);
                        EditorGUILayout.LabelField(
                            "配置保存在 ProjectSettings 下，可提交至 Git 供团队成员共享路径设置。",
                            _wrappedMiniLabelStyle);

                        EditorGUILayout.Space(6f);
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            if (GUILayout.Button("恢复默认配置", GUILayout.Width(110f), GUILayout.Height(26f)))
                            {
                                if (EditorUtility.DisplayDialog(
                                        "恢复默认配置",
                                        "将路径重置为默认值（Configs / Assets/ConfigData / Assets/ConfigData/Configs），是否继续？",
                                        "重置",
                                        "取消"))
                                {
                                    _settings.ResetDefaults();
                                    RefreshScanSummary();
                                }
                            }

                            if (GUILayout.Button("打开配置文件目录", GUILayout.Width(128f), GUILayout.Height(26f)))
                            {
                                if (!File.Exists(ConfGenSettings.SettingsFilePath))
                                    _settings.Save();
                                EditorUtility.RevealInFinder(ConfGenSettings.SettingsFilePath);
                            }

                            GUILayout.FlexibleSpace();

                            if (GUILayout.Button("返回生成页", GUILayout.Width(96f), GUILayout.Height(26f)))
                                _navPage = (int)NavPage.Generate;
                        }
                    }

                    EditorGUILayout.Space(14f);
                }
                GUILayout.Space(12f);
            }
            EditorGUILayout.EndScrollView();
        }

        private static string DrawFolderField(string label, string current, string panelTitle)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                current = EditorGUILayout.TextField(label, current);

                if (GUILayout.Button("选择…", GUILayout.Width(58f)))
                {
                    string initial = ConfGenSettings.ResolveFullPath(current);
                    if (!Directory.Exists(initial))
                        initial = ConfGenSettings.ProjectRoot;

                    string selected = EditorUtility.OpenFolderPanel(panelTitle, initial, string.Empty);
                    if (!string.IsNullOrEmpty(selected))
                    {
                        current = ConfGenSettings.NormalizeToProjectRelative(selected);
                        GUI.changed = true;
                    }
                }

                string resolved = ConfGenSettings.ResolveFullPath(current);
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(resolved) || !Directory.Exists(resolved)))
                {
                    if (GUILayout.Button("打开", GUILayout.Width(46f)))
                        EditorUtility.RevealInFinder(resolved);
                }
            }

            return current;
        }

        private void RefreshScanSummary()
        {
            _scanSummary = _settings != null ? _settings.CollectScanSummary() : null;
        }

        private void DrawSectionHeader(string title)
        {
            EditorGUILayout.LabelField(title, _sectionHeaderStyle);
            Rect line = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true));
            Color lineColor = EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.14f) : new Color(0f, 0f, 0f, 0.18f);
            EditorGUI.DrawRect(line, lineColor);
            EditorGUILayout.Space(5f);
        }

        private void DrawSubHeader(string title)
        {
            Rect rect = GUILayoutUtility.GetRect(1f, 20f, GUILayout.ExpandWidth(true));
            Color bg = EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.06f) : new Color(0f, 0f, 0f, 0.06f);
            EditorGUI.DrawRect(rect, bg);
            GUI.Label(new Rect(rect.x + 6f, rect.y + 1f, rect.width - 12f, rect.height), title, _subHeaderStyle);
            EditorGUILayout.Space(3f);
        }

        private static void DrawVerticalDivider()
        {
            Rect rect = GUILayoutUtility.GetRect(1f, 1f, GUILayout.Width(1f), GUILayout.ExpandHeight(true));
            Color color = EditorGUIUtility.isProSkin ? new Color(0.1f, 0.1f, 0.1f) : new Color(0.65f, 0.65f, 0.65f);
            EditorGUI.DrawRect(rect, color);
        }

        private static void DrawSelectablePath(string label, string path)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(label);
                EditorGUILayout.SelectableLabel(
                    path ?? string.Empty,
                    EditorStyles.textField,
                    GUILayout.Height(EditorGUIUtility.singleLineHeight));
            }
        }

        private void EnsureStyles()
        {
            if (_sectionHeaderStyle != null) return;

            _sectionHeaderStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 12
            };
            _subHeaderStyle = new GUIStyle(EditorStyles.label)
            {
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft
            };
            _sidebarItemStyle = new GUIStyle(EditorStyles.label)
            {
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(14, 8, 4, 4),
                fontSize = 12
            };
            _sidebarItemSelectedStyle = new GUIStyle(_sidebarItemStyle)
            {
                fontStyle = FontStyle.Bold
            };
            _sidebarItemSelectedStyle.normal.textColor = Color.white;
            _badgeStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 13
            };
            _wrappedMiniLabelStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                wordWrap = true
            };
        }
    }
}
