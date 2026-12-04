#if UNITY_EDITOR
// 菜单：钟声 / 音效 / ...
//
// 只做两件事：
//   1) 把 Assets/Sound/音效 里已经存在的音频按文件名关键字绑进音效表（SfxLibrary）；
//   2) 校验四个动作槽位是否都绑上了、导入设置会不会让首次播放卡一下。
//
// 设计约束（与项目既有约定一致）：
// - 音频资产留在 Assets/Sound/音效，不搬到 Resources；运行时只认 SfxLibrary 里的引用。
// - 生成的是普通 .asset + Inspector 可改的字段，用户随时能替换/调音量。
// - 音量绝对值、音高抖动、最小间隔都是「手感参数」，工具不覆盖用户手改过的值，
//   只填空槽位（已绑定的槽位保持原样，除非加 -force）。
using System.Collections.Generic;
using System.IO;
using Ring.Audio;
using Ring.Core;
using UnityEditor;
using UnityEngine;

namespace Ring.EditorTools
{
    /// <summary>动作音效的一键绑定与校验。</summary>
    public static class SfxSetupTools
    {
        /// <summary>音频素材目录（相对于工程根）。</summary>
        public const string SfxFolder = "Assets/Sound/音效";

        /// <summary>音效表所在目录。</summary>
        public const string LibraryFolder = "Assets/Resources/Audio";

        /// <summary>按文件名关键字把现有素材绑进音效表；已绑定的槽位默认不动。</summary>
        [MenuItem("钟声/音效/从素材生成音效库", false, 30)]
        public static void BuildLibrary()
        {
            SfxLibrary library = AssetDatabase.LoadAssetAtPath<SfxLibrary>(SfxLibrary.DefaultAssetPath);
            bool created = false;
            if (library == null)
            {
                EnsureFolder(LibraryFolder);
                library = ScriptableObject.CreateInstance<SfxLibrary>();
                AssetDatabase.CreateAsset(library, SfxLibrary.DefaultAssetPath);
                created = true;
            }

            List<AudioClip> clips = LoadClips();
            if (clips.Count == 0)
            {
                EditorUtility.DisplayDialog("钟声 · 音效库",
                    "在 " + SfxFolder + " 里没有找到音频文件。\n先放 .wav / .mp3 再执行本菜单。", "好");
                return;
            }

            var report = new ValidationReport();
            if (created)
            {
                report.Info("音效库", "已新建 " + SfxLibrary.DefaultAssetPath + "。");
            }

            // 槽位数量/顺序由枚举决定：旧资产条目数不对时先补齐，否则新槽位没有可写的条目。
            int fixedEntries = library.EnsureEntries();
            if (fixedEntries > 0)
            {
                report.Warn("音效库", "条目数已补齐到 " + SfxCues.Count + " 条（改动 " + fixedEntries + " 条）。");
            }

            for (int i = 0; i < SfxCues.Count; i++)
            {
                SfxCue cue = (SfxCue)i;
                if (cue == SfxCue.None)
                {
                    continue;
                }

                AudioClip existing = library.GetClip(cue);
                if (existing != null)
                {
                    report.Info(cue.ToDisplayName(), "已绑定 " + existing.name + "，保持不变。");
                    continue;
                }

                AudioClip match = FindClip(clips, cue);
                if (match == null)
                {
                    report.Warn(cue.ToDisplayName(), "没有匹配到素材（关键字「" + cue.ToFileNameHint()
                        + "」），请手动拖入。");
                    continue;
                }

                library.SetClip(cue, match);
                EnsureSfxImportSettings(AssetDatabase.GetAssetPath(match));
                report.Info(cue.ToDisplayName(), "已绑定 " + match.name + "。");
            }

            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("【钟声】音效库绑定\n" + report.ToText());
            Selection.activeObject = library;
            EditorGUIUtility.PingObject(library);
            EditorUtility.DisplayDialog("钟声 · 音效库",
                created ? "已生成音效表，详见 Console。请检查每个槽位的音量与音高抖动。" : "音效表已更新，详见 Console。",
                "好");
        }

        /// <summary>校验音效表与导入设置（不改任何东西）。</summary>
        [MenuItem("钟声/音效/校验音效库", false, 31)]
        public static void ValidateLibrary()
        {
            var report = new ValidationReport();
            SfxLibrary library = AssetDatabase.LoadAssetAtPath<SfxLibrary>(SfxLibrary.DefaultAssetPath);
            if (library == null)
            {
                report.Error("音效库", "找不到 " + SfxLibrary.DefaultAssetPath
                    + "。请执行「钟声/音效/从素材生成音效库」。");
                Debug.LogError("【钟声】音效校验\n" + report.ToText());
                return;
            }

            library.CollectIssues(report);

            for (int i = 0; i < SfxCues.Count; i++)
            {
                AudioClip clip = library.GetClip((SfxCue)i);
                if (clip == null)
                {
                    continue;
                }

                string path = AssetDatabase.GetAssetPath(clip);
                AudioImporter importer = AssetImporter.GetAtPath(path) as AudioImporter;
                if (importer == null)
                {
                    report.Warn(clip.name, "不是可导入的音频资产（" + path + "）。");
                    continue;
                }

                if (!importer.defaultSampleSettings.preloadAudioData)
                {
                    report.Warn(clip.name, "preloadAudioData 关闭：首次触发会临时解码，可能卡一帧。"
                        + "执行「钟声/音效/从素材生成音效库」可自动修正导入设置。");
                }            }

            Debug.Log("【钟声】音效校验\n" + report.ToText());
            EditorUtility.DisplayDialog("钟声 · 音效校验",
                report.IsClean ? "全部通过。" : "有问题，详见 Console。", "好");
        }

        /// <summary>短音效建议：预加载 + 解码进内存，避免首次触发掉帧。</summary>
        private static void EnsureSfxImportSettings(string path)
        {
            AudioImporter importer = AssetImporter.GetAtPath(path) as AudioImporter;
            if (importer == null)
            {
                return;
            }

            bool dirty = false;
            // preloadAudioData 在 2022.2+ 移进了 SampleSettings（按平台），只能整块读回来再写。
            AudioImporterSampleSettings settings = importer.defaultSampleSettings;
            if (!settings.preloadAudioData)
            {
                settings.preloadAudioData = true;
                dirty = true;
            }

            if (dirty)
            {
                importer.defaultSampleSettings = settings;
            }

            if (importer.loadInBackground)
            {
                importer.loadInBackground = false;
                dirty = true;
            }

            if (dirty)
            {
                importer.SaveAndReimport();
            }
        }

        private static List<AudioClip> LoadClips()
        {
            var clips = new List<AudioClip>();
            string[] guids = AssetDatabase.FindAssets("t:AudioClip", new[] { SfxFolder });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                if (clip != null)
                {
                    clips.Add(clip);
                }
            }

            return clips;
        }

        /// <summary>按文件名关键字找素材；多个命中时取文件名最短的（通常是主素材而不是变体）。</summary>
        private static AudioClip FindClip(List<AudioClip> clips, SfxCue cue)
        {
            string hint = cue.ToFileNameHint();
            AudioClip best = null;
            for (int i = 0; i < clips.Count; i++)
            {
                AudioClip clip = clips[i];
                string fileName = Path.GetFileNameWithoutExtension(clip.name);
                if (string.IsNullOrEmpty(fileName)
                    || fileName.IndexOf(hint, System.StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                if (best == null || fileName.Length < best.name.Length)
                {
                    best = clip;
                }
            }

            return best;
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
            {
                return;
            }

            string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            string leaf = Path.GetFileName(folder);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
            {
                EnsureFolder(parent);
            }

            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
#endif
