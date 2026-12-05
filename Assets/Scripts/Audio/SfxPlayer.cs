using UnityEngine;

namespace Ring.Audio
{
    /// <summary>
    /// 动作音效的唯一播放入口。
    ///
    /// 设计口径：
    /// - 一个隐藏宿主（<see cref="SfxHost"/>）+ 固定几路 AudioSource，第一次播放时惰性创建，
    ///   不往场景里加物体，也不要求任何角色预挂 AudioSource；退出 Play 后静态状态自然清空；
    /// - 全部按 2D 播（<c>spatialBlend = 0</c>）：镜头固定、同屏最多五人，靠音量差区分主次
    ///   比靠声像更稳，也不会因相机距离产生忽大忽小；
    /// - 一次性音效按 <see cref="SfxCue"/> 分别限流（<see cref="SfxLibrary.SfxClip.minInterval"/>），
    ///   高攻速连击时丢掉过密的重复触发，避免削波；优先用空闲声道，全忙时抢占「最先结束」的那路；
    /// - 环境音走独立的循环声道（<see cref="PlayLoop"/> / <see cref="StopLoop"/>），带淡入淡出，
    ///   支持多条同时存在（雨声 + 蒸汽），不占总声道。
    ///
    /// 参数约定：玩家动作音量接近 1，人机压低（0.35~0.6），细的倍率写在调用点，
    /// 绝对音量留给 <see cref="SfxLibrary"/> 统一调。
    /// </summary>
    public static class SfxPlayer
    {
        private const string HostName = "SfxPlayer";

        private static SfxHost host;

        /// <summary>全局静音告警是否已打过（每次进入 Play 只提示一次，避免刷屏）。</summary>
        private static bool warnedSilent;

        /// <summary>临时总开关（剧情静音、结算界面等场景用；设置面板的滑条走 AudioListener.volume）。</summary>
        public static bool Muted { get; set; }

        /// <summary>播一个一次性动作音效。</summary>
        /// <param name="cue">槽位。</param>
        /// <param name="volumeScale">调用方倍率，最终音量 = 总音量 × 槽位音量 × 本值。</param>
        /// <param name="pitchScale">额外音高倍率，在槽位随机抖动之后再相乘。</param>
        public static void Play(SfxCue cue, float volumeScale = 1f, float pitchScale = 1f)
        {
            if (Muted || cue == SfxCue.None)
            {
                return;
            }

            WarnIfMasterSilent();

            SfxHost target = EnsureHost();
            if (target != null)
            {
                target.PlayOneShot(cue, volumeScale, pitchScale);
            }
        }

        /// <summary>
        /// 全局音量是 0 时，所有音效都不会响，但代码层面看不出任何异常；
        /// 这里主动喊一次，避免把「设置面板音量被存成 0」误判成音效没接上。
        /// </summary>
        private static void WarnIfMasterSilent()
        {
            if (warnedSilent || AudioListener.volume > 0.0001f)
            {
                return;
            }

            warnedSilent = true;
            Debug.LogWarning("[音效] AudioListener.volume = 0，所有音效都会被静音。"
                + "请检查设置面板的音量滑条；存档键为 PlayerPrefs「Ring.Volume」。");
        }

        /// <summary>开始一条循环环境音；返回句柄，交给 <see cref="StopLoop"/> 淡出。</summary>
        public static SfxHandle PlayLoop(SfxCue cue, float volumeScale = 1f, float fadeInSeconds = 0.6f)
        {
            if (Muted || cue == SfxCue.None)
            {
                return null;
            }

            SfxHost target = EnsureHost();
            return target != null ? target.PlayLoop(cue, volumeScale, fadeInSeconds) : null;
        }

        /// <summary>淡出并停止一条循环环境音；句柄为空时什么也不做。</summary>
        public static void StopLoop(SfxHandle handle, float fadeOutSeconds = 0.6f)
        {
            if (handle == null)
            {
                return;
            }

            if (handle.Host != null)
            {
                handle.Host.StopLoop(handle, fadeOutSeconds);
            }
        }

        /// <summary>丢弃缓存（重新加载音效表 / 自动化测试用）。</summary>
        public static void ResetCache()
        {
            warnedSilent = false;
            if (host != null)
            {
                host.ResetCache();
            }
        }

        private static SfxHost EnsureHost()
        {
            if (host != null)
            {
                return host;
            }

            if (!Application.isPlaying)
            {
                return null;
            }

            GameObject go = new GameObject(HostName);
            // 不进场景文件、不参与保存；DontDestroyOnLoad 保证换场景/重开局后动作音效仍在。
            go.hideFlags = HideFlags.DontSave;
            Object.DontDestroyOnLoad(go);
            host = go.AddComponent<SfxHost>();
            return host;
        }
    }

    /// <summary>循环环境音句柄。</summary>
    public sealed class SfxHandle
    {
        internal SfxHost Host;
        internal AudioSource Source;

        /// <summary>这条环境音是否还在响。</summary>
        public bool IsPlaying
        {
            get { return Source != null && Source.isPlaying; }
        }
    }
}
