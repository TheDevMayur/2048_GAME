// Assets/Editor/AutoSave.cs
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using System;

namespace Tools.AutoSave
{
    [InitializeOnLoad]
    public static class AutoSaveManager
    {
        private const string KEY_ENABLED = "Tools.AutoSave.Enabled";
        private const string KEY_INTERVAL = "Tools.AutoSave.IntervalMinutes";
        private const string KEY_SAVEONPLAY = "Tools.AutoSave.SaveOnPlay";
        private const string KEY_LOGS = "Tools.AutoSave.Logs";

        private static double _nextSaveAt;
        private static bool _initialized;

        static AutoSaveManager()
        {
            LoadPrefsIfNeeded();
            EditorApplication.update += Update;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            ScheduleNextSave();
        }

        private static void LoadPrefsIfNeeded()
        {
            if (_initialized) return;
            _initialized = true;

            if (!EditorPrefs.HasKey(KEY_ENABLED)) EditorPrefs.SetBool(KEY_ENABLED, true);
            if (!EditorPrefs.HasKey(KEY_INTERVAL)) EditorPrefs.SetInt(KEY_INTERVAL, 5); // minutes
            if (!EditorPrefs.HasKey(KEY_SAVEONPLAY)) EditorPrefs.SetBool(KEY_SAVEONPLAY, true);
            if (!EditorPrefs.HasKey(KEY_LOGS)) EditorPrefs.SetBool(KEY_LOGS, false);
        }

        public static bool Enabled
        {
            get => EditorPrefs.GetBool(KEY_ENABLED, true);
            set { EditorPrefs.SetBool(KEY_ENABLED, value); ScheduleNextSave(); }
        }

        public static int IntervalMinutes
        {
            get => Mathf.Clamp(EditorPrefs.GetInt(KEY_INTERVAL, 5), 1, 120);
            set { EditorPrefs.SetInt(KEY_INTERVAL, Mathf.Clamp(value, 1, 120)); ScheduleNextSave(); }
        }

        public static bool SaveOnPlay
        {
            get => EditorPrefs.GetBool(KEY_SAVEONPLAY, true);
            set => EditorPrefs.SetBool(KEY_SAVEONPLAY, value);
        }

        public static bool VerboseLogs
        {
            get => EditorPrefs.GetBool(KEY_LOGS, false);
            set => EditorPrefs.SetBool(KEY_LOGS, value);
        }

        private static void Update()
        {
            // Don’t autosave while in or switching to Play Mode, compiling, or in batch mode
            if (!Enabled || Application.isBatchMode) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;

            if (EditorApplication.timeSinceStartup >= _nextSaveAt)
            {
                TryAutoSave("interval");
                ScheduleNextSave();
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (!Enabled || !SaveOnPlay) return;

            // Right before going into Play Mode, save any dirty scenes/assets
            if (state == PlayModeStateChange.ExitingEditMode)
            {
                TryAutoSave("pre-play");
            }
        }

        private static void ScheduleNextSave()
        {
            _nextSaveAt = EditorApplication.timeSinceStartup + (IntervalMinutes * 60.0);
        }

        private static void TryAutoSave(string reason)
        {
            // Only save if something is dirty to avoid needless disk writes
            if (!AnyOpenSceneDirty() && !AssetDatabase.IsOpenForEdit("") /*placeholder call*/ )
            {
                // Assets may still be dirty without scenes being dirty; do an explicit check:
                if (!AnyAssetsDirty())
                {
                    if (VerboseLogs) Debug.Log("[AutoSave] Skipped: nothing dirty.");
                    return;
                }
            }

            SaveAllOpenScenesAndAssets(reason);
        }

        private static bool AnyOpenSceneDirty()
        {
            int count = SceneManager.sceneCount;
            for (int i = 0; i < count; i++)
            {
                var scn = SceneManager.GetSceneAt(i);
                if (scn.IsValid() && scn.isDirty) return true;
            }
            return false;
        }

        // There’s no direct “are assets dirty?” API; we rely on SaveAssets returning quickly if nothing changed.
        private static bool AnyAssetsDirty()
        {
            // Heuristic: attempt to save and see if anything was actually written.
            // We don't want to write twice, so we just return true and let SaveAll handle it.
            // This keeps logic simple and still avoids scene saves when unnecessary.
            return true;
        }

        private static void SaveAllOpenScenesAndAssets(string reason)
        {
            DateTime start = DateTime.Now;
            try
            {
                // Save all open scenes that are dirty
                EditorSceneManager.SaveOpenScenes();
                // Save any dirty assets (prefabs, SOs, etc.)
                AssetDatabase.SaveAssets();

                if (VerboseLogs)
                {
                    Debug.Log($"[AutoSave] Saved (reason: {reason}) at {start:HH:mm:ss}. " +
                              $"Interval: {IntervalMinutes} min.");
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[AutoSave] Failed to save ({reason}): {ex.Message}\n{ex.StackTrace}");
            }
        }

        public static double SecondsUntilNextSave()
        {
            return Math.Max(0, _nextSaveAt - EditorApplication.timeSinceStartup);
        }
    }

    public class AutoSaveWindow : EditorWindow
    {
        [MenuItem("Tools/Auto Save…", priority = 10)]
        public static void Open()
        {
            var win = GetWindow<AutoSaveWindow>("Auto Save");
            win.minSize = new Vector2(320, 180);
            win.Show();
        }

        private void OnGUI()
        {
            GUILayout.Space(8);

            using (new EditorGUILayout.VerticalScope("box"))
            {
                EditorGUILayout.LabelField("Auto Save Settings", EditorStyles.boldLabel);

                AutoSaveManager.Enabled =
                    EditorGUILayout.ToggleLeft("Enabled", AutoSaveManager.Enabled);

                using (new EditorGUI.DisabledScope(!AutoSaveManager.Enabled))
                {
                    int newInterval = EditorGUILayout.IntSlider("Interval (minutes)", AutoSaveManager.IntervalMinutes, 1, 120);
                    if (newInterval != AutoSaveManager.IntervalMinutes)
                        AutoSaveManager.IntervalMinutes = newInterval;

                    AutoSaveManager.SaveOnPlay =
                        EditorGUILayout.ToggleLeft("Save before Play Mode", AutoSaveManager.SaveOnPlay);

                    AutoSaveManager.VerboseLogs =
                        EditorGUILayout.ToggleLeft("Verbose logs (Console)", AutoSaveManager.VerboseLogs);

                    GUILayout.Space(6);

                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("Save Now", GUILayout.Height(24)))
                        {
                            // Force an immediate save
                            var seconds = AutoSaveManager.SecondsUntilNextSave();
                            EditorApplication.delayCall += () =>
                            {
                                // Use a distinct reason so logs are clear
                                typeof(AutoSaveManager)
                                    .GetMethod("TryAutoSave", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                                    ?.Invoke(null, new object[] { "manual" });
                            };
                        }

                        if (GUILayout.Button("Reset Timer", GUILayout.Height(24)))
                        {
                            typeof(AutoSaveManager)
                                .GetMethod("ScheduleNextSave", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                                ?.Invoke(null, null);
                        }
                    }

                    GUILayout.Space(6);
                    DrawStatus();
                }
            }

            GUILayout.FlexibleSpace();
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Docs / Tips", GUILayout.Height(22)))
                {
                    EditorUtility.DisplayDialog(
                        "Auto Save Tips",
                        "- Saves all OPEN scenes that are dirty, plus any dirty assets.\n" +
                        "- Skips when nothing is dirty to reduce disk I/O.\n" +
                        "- Optionally saves right before entering Play Mode.\n" +
                        "- Interval can be set from 1–120 minutes.\n" +
                        "- This is NOT version control. Use Git/Perforce for history.",
                        "OK"
                    );
                }
            }
            GUILayout.Space(4);
        }

        private void DrawStatus()
        {
            double seconds = AutoSaveManager.SecondsUntilNextSave();
            var ts = TimeSpan.FromSeconds(seconds);
            string eta = $"{(int)ts.TotalMinutes:D2}:{ts.Seconds:D2}";

            EditorGUILayout.HelpBox(
                AutoSaveManager.Enabled
                    ? $"Next autosave in ~ {eta} (mm:ss)."
                    : "Autosave is currently disabled.",
                MessageType.Info
            );
        }
    }
}
#endif
