using Ring.Core;
using UnityEngine;

namespace Ring.Audio
{
    /// <summary>
    /// 动作音效总表 —— 「换音频不改码」的落点。
    ///
    /// 数组按 <see cref="SfxCue"/> 的枚举值下标排列，第 i 条就是第 i 个槽位；每条含
    /// 音频 + 音量 + 随机音高幅度 + 最小间隔。运行时由 <see cref="SfxPlayer"/> 从
    /// <c>Resources/Audio/SfxLibrary</c> 取这张表；资产缺失时只是不发声并打一条警告。
    ///
    /// 素材放在 <c>Assets/Sound/音效</c>（不在 Resources 里），所以必须通过本资产引用，
    /// 不要改成按文件名 Resources.Load。
    /// </summary>
    [CreateAssetMenu(fileName = "SfxLibrary", menuName = "钟声/音效库", order = 20)]
    public sealed class SfxLibrary : ScriptableObject
    {
        /// <summary>资产默认路径（编辑器工具生成/校验用）。</summary>
        public const string DefaultAssetPath = "Assets/Resources/Audio/SfxLibrary.asset";

        /// <summary>运行时 Resources 相对路径（不带扩展名）。</summary>
        public const string ResourcePath = "Audio/SfxLibrary";

        /// <summary>一条槽位的播放配置。</summary>
        [System.Serializable]
        public sealed class SfxClip
        {
            [Tooltip("留空 = 该槽位静音（不会报错）。")]
            public AudioClip clip;

            [Range(0f, 1f)]
            [Tooltip("相对本槽位的音量；最终音量 = 总音量 × 本值 × 调用方倍率。")]
            public float volume = 0.85f;

            [Range(0f, 0.3f)]
            [Tooltip("每次播放的音高随机幅度（±）；0.05 ≈ ±5%，连击时不至于像复读机。")]
            public float pitchJitter = 0.05f;

            [Range(0f, 0.5f)]
            [Tooltip("最小重播间隔（秒）。高攻速连击时会丢掉过密的重复触发。")]
            public float minInterval = 0.04f;
        }

        [Header("总音量（与设置面板的 AudioListener 音量相乘）")]
        [Range(0f, 1f)]
        [SerializeField]
        private float masterVolume = 0.8f;

        [SerializeField]
        [Tooltip("按 SfxCue 顺序排列，长度 = SfxCues.Count（23）。缺条目会在运行时静音该槽位，"
                 + "用菜单「钟声/音效/从素材生成音效库」补全。")]
        private SfxClip[] clips = new SfxClip[0];

        /// <summary>总音量，已收进 0..1。</summary>
        public float MasterVolume
        {
            get { return Mathf.Clamp01(masterVolume); }
        }

        /// <summary>配置条目数（应当等于 <see cref="SfxCues.Count"/>）。</summary>
        public int EntryCount
        {
            get { return clips != null ? clips.Length : 0; }
        }

        /// <summary>取槽位配置；越界或未配置返回 null。</summary>
        public SfxClip Get(SfxCue cue)
        {
            int index = (int)cue;
            if (clips == null || index < 0 || index >= clips.Length)
            {
                return null;
            }

            return clips[index];
        }

        /// <summary>取槽位当前音频（没绑定则为 null）。</summary>
        public AudioClip GetClip(SfxCue cue)
        {
            SfxClip entry = Get(cue);
            return entry != null ? entry.clip : null;
        }

        /// <summary>编辑器绑定/替换音频用。</summary>
        public void SetClip(SfxCue cue, AudioClip clip)
        {
            SfxClip entry = Get(cue);
            if (entry != null)
            {
                entry.clip = clip;
            }
        }

        /// <summary>运行时加载（找不到返回 null，由调用方决定是否告警）。</summary>
        public static SfxLibrary LoadRuntime()
        {
            return Resources.Load<SfxLibrary>(ResourcePath);
        }

        /// <summary>某个槽位的默认播放参数（新槽位 / 补全条目时用）。</summary>
        public static SfxClip CreateEntry(SfxCue cue)
        {
            var entry = new SfxClip();
            switch (cue)
            {
                case SfxCue.None:
                    entry.volume = 0f;
                    entry.pitchJitter = 0f;
                    entry.minInterval = 0f;
                    break;
                case SfxCue.BasicSwordsman:
                    entry.volume = 0.85f;
                    entry.pitchJitter = 0.06f;
                    break;
                case SfxCue.BasicSteam:
                    entry.volume = 0.8f;
                    entry.pitchJitter = 0.05f;
                    entry.minInterval = 0.06f;
                    break;
                case SfxCue.BasicSpartan:
                    entry.volume = 0.85f;
                    entry.pitchJitter = 0.05f;
                    entry.minInterval = 0.06f;
                    break;
                case SfxCue.BasicRanger:
                    entry.volume = 0.85f;
                    entry.pitchJitter = 0.04f;
                    entry.minInterval = 0.05f;
                    break;
                case SfxCue.BasicClockmaker:
                    entry.volume = 0.8f;
                    entry.pitchJitter = 0.05f;
                    entry.minInterval = 0.06f;
                    break;
                case SfxCue.SkillSwordDomain:
                    entry.volume = 0.9f;
                    entry.pitchJitter = 0f;
                    entry.minInterval = 0.5f;
                    break;
                case SfxCue.SkillSteamSpray:
                    entry.volume = 0.85f;
                    entry.pitchJitter = 0.04f;
                    entry.minInterval = 0.2f;
                    break;
                case SfxCue.SkillSteamVent:
                    entry.volume = 0.8f;
                    entry.pitchJitter = 0.03f;
                    entry.minInterval = 0.2f;
                    break;
                case SfxCue.SkillSpartanSweep:
                    entry.volume = 0.85f;
                    entry.pitchJitter = 0.05f;
                    entry.minInterval = 0.15f;
                    break;
                case SfxCue.SkillRangerHeavy:
                    entry.volume = 0.85f;
                    entry.pitchJitter = 0.03f;
                    entry.minInterval = 0.15f;
                    break;
                case SfxCue.SkillClockAgeThrow:
                case SfxCue.SkillClockAgeSpin:
                    entry.volume = 0.8f;
                    entry.pitchJitter = 0.04f;
                    entry.minInterval = 0.15f;
                    break;
                case SfxCue.SkillClockRewind:
                case SfxCue.SkillClockPendulum:
                    entry.volume = 0.85f;
                    entry.pitchJitter = 0f;
                    entry.minInterval = 0.3f;
                    break;
                case SfxCue.SkillClockReverse:
                    entry.volume = 0.9f;
                    entry.pitchJitter = 0f;
                    entry.minInterval = 0.5f;
                    break;
                case SfxCue.Whoosh:
                    entry.volume = 0.5f;
                    entry.pitchJitter = 0.08f;
                    entry.minInterval = 0.06f;
                    break;
                case SfxCue.Bell:
                    entry.volume = 0.9f;
                    entry.pitchJitter = 0f;
                    entry.minInterval = 0.3f;
                    break;
                case SfxCue.UiClick:
                    entry.volume = 0.7f;
                    entry.pitchJitter = 0.03f;
                    entry.minInterval = 0.03f;
                    break;
                case SfxCue.AmbienceBambooRain:
                    entry.volume = 0.45f;
                    entry.pitchJitter = 0f;
                    entry.minInterval = 0f;
                    break;
                case SfxCue.SteamWarn:
                    entry.volume = 0.6f;
                    entry.pitchJitter = 0.02f;
                    entry.minInterval = 0.5f;
                    break;
                case SfxCue.SteamVent:
                    entry.volume = 0.75f;
                    entry.pitchJitter = 0.03f;
                    entry.minInterval = 0.5f;
                    break;
                case SfxCue.VineEntangle:
                    entry.volume = 0.7f;
                    entry.pitchJitter = 0.06f;
                    entry.minInterval = 0.15f;
                    break;
            }

            return entry;
        }

        /// <summary>把条目数组补齐/裁剪到 <see cref="SfxCues.Count"/>，已有的条目保持不动。</summary>
        /// <returns>改动条数。</returns>
        public int EnsureEntries()
        {
            int count = SfxCues.Count;
            int changed = 0;
            if (clips == null || clips.Length != count)
            {
                var resized = new SfxClip[count];
                for (int i = 0; i < count; i++)
                {
                    resized[i] = clips != null && i < clips.Length && clips[i] != null
                        ? clips[i]
                        : CreateEntry((SfxCue)i);
                }

                changed = Mathf.Abs((clips != null ? clips.Length : 0) - count);
                clips = resized;
            }

            for (int i = 0; i < count; i++)
            {
                if (clips[i] == null)
                {
                    clips[i] = CreateEntry((SfxCue)i);
                    changed++;
                }
            }

            return changed;
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            EnsureEntries();
        }
#endif

        /// <summary>校验：每个槽位是否有配置、音频是否绑定。</summary>
        public void CollectIssues(ValidationReport report)
        {
            if (report == null)
            {
                return;
            }

            if (EntryCount != SfxCues.Count)
            {
                report.Warn("音效库", "配置条目 " + EntryCount + " 条，应为 " + SfxCues.Count
                    + " 条；缺条目会让新槽位静音。执行「钟声/音效/从素材生成音效库」可补全。");
            }

            for (int i = 0; i < SfxCues.Count; i++)
            {
                SfxCue cue = (SfxCue)i;
                if (cue == SfxCue.None)
                {
                    continue;
                }

                SfxClip entry = Get(cue);
                if (entry == null)
                {
                    report.Error("音效库", cue.ToDisplayName() + "：没有对应的配置条目。");
                    continue;
                }

                if (entry.clip == null)
                {
                    report.Warn("音效库", cue.ToDisplayName() + "：音频未绑定，该动作会静音。");
                    continue;
                }

                report.Info("音效库", cue.ToDisplayName() + "：" + entry.clip.name
                    + "｜音量 " + entry.volume.ToString("0.00")
                    + "｜音高抖动 ±" + entry.pitchJitter.ToString("0.00")
                    + "｜最小间隔 " + entry.minInterval.ToString("0.00") + "s");
            }
        }
    }
}
