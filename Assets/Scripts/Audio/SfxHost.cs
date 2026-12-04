using System.Collections;
using UnityEngine;

namespace Ring.Audio
{
    /// <summary>
    /// 音效宿主：装载声道池、读音效表、处理限流与淡入淡出。
    /// 不进 Inspector、不加进场景，由 <see cref="SfxPlayer"/> 运行时创建在 <c>DontDestroyOnLoad</c> 的隐藏物体上。
    ///
    /// 单文件单 MonoBehaviour，是为了让 Unity 能正常识别脚本资产（同名类规则）。
    /// </summary>
    [AddComponentMenu("")]
    public sealed class SfxHost : MonoBehaviour
    {
        /// <summary>一次性音效声道数：五名角色 + 钟声同时响也够用。</summary>
        private const int VoiceCount = 10;

        private AudioSource[] voices;
        private int cursor;
        private readonly float[] lastPlayed = new float[SfxCues.Count];

        private SfxLibrary library;
        private bool libraryResolved;
        private bool missingLibraryLogged;
        private bool missingEntryLogged;

        /// <summary>丢弃缓存：音效表按需重新加载，限流计时清零（不改声道）。</summary>
        public void ResetCache()
        {
            library = null;
            libraryResolved = false;
            missingLibraryLogged = false;
            for (int i = 0; i < lastPlayed.Length; i++)
            {
                lastPlayed[i] = 0f;
            }
        }

        public void PlayOneShot(SfxCue cue, float volumeScale, float pitchScale)
        {
            SfxLibrary.SfxClip entry = ResolveEntry(cue);
            if (entry == null)
            {
                return;
            }

            int index = (int)cue;
            float now = Time.unscaledTime;
            if (index >= 0 && index < lastPlayed.Length
                && now - lastPlayed[index] < Mathf.Max(0f, entry.minInterval))
            {
                return;
            }

            if (index >= 0 && index < lastPlayed.Length)
            {
                lastPlayed[index] = now;
            }

            AudioSource voice = RentVoice();
            if (voice == null)
            {
                return;
            }

            float jitter = Mathf.Clamp(entry.pitchJitter, 0f, 0.3f);
            voice.loop = false;
            voice.clip = entry.clip;
            voice.pitch = Mathf.Clamp((1f + Random.Range(-jitter, jitter)) * pitchScale, 0.3f, 3f);
            voice.volume = VolumeOf(entry, volumeScale);
            voice.Play();
        }

        public SfxHandle PlayLoop(SfxCue cue, float volumeScale, float fadeInSeconds)
        {
            SfxLibrary.SfxClip entry = ResolveEntry(cue);
            if (entry == null)
            {
                return null;
            }

            var go = new GameObject("SfxLoop_" + cue);
            go.transform.SetParent(transform, false);
            go.hideFlags = HideFlags.DontSave;
            AudioSource source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = true;
            source.spatialBlend = 0f;
            source.bypassEffects = true;
            source.bypassListenerEffects = true;
            source.clip = entry.clip;
            source.pitch = 1f;
            source.volume = 0f;
            source.Play();

            var handle = new SfxHandle { Host = this, Source = source };
            StartCoroutine(FadeLoop(source, 0f, VolumeOf(entry, volumeScale), fadeInSeconds, false));
            return handle;
        }

        public void StopLoop(SfxHandle handle, float fadeOutSeconds)
        {
            AudioSource source = handle != null ? handle.Source : null;
            if (handle != null)
            {
                handle.Source = null;
            }

            if (source == null)
            {
                return;
            }

            if (fadeOutSeconds <= 0.001f || !isActiveAndEnabled)
            {
                source.Stop();
                Destroy(source.gameObject);
                return;
            }

            StartCoroutine(FadeLoop(source, source.volume, 0f, fadeOutSeconds, true));
        }

        private float VolumeOf(SfxLibrary.SfxClip entry, float volumeScale)
        {
            float master = library != null ? library.MasterVolume : 1f;
            return Mathf.Clamp01(master * entry.volume * volumeScale);
        }

        private IEnumerator FadeLoop(AudioSource source, float from, float to, float seconds, bool destroyAtEnd)
        {
            if (source == null)
            {
                yield break;
            }

            if (seconds > 0.001f)
            {
                float elapsed = 0f;
                while (elapsed < seconds)
                {
                    elapsed += Time.unscaledDeltaTime;
                    if (source == null)
                    {
                        yield break;
                    }

                    source.volume = Mathf.Lerp(from, to, Mathf.Clamp01(elapsed / seconds));
                    yield return null;
                }
            }

            if (source == null)
            {
                yield break;
            }

            source.volume = to;
            if (destroyAtEnd)
            {
                source.Stop();
                Destroy(source.gameObject);
            }
        }

        private SfxLibrary.SfxClip ResolveEntry(SfxCue cue)
        {
            if (!libraryResolved)
            {
                libraryResolved = true;
                library = SfxLibrary.LoadRuntime();
                if (library == null && !missingLibraryLogged)
                {
                    missingLibraryLogged = true;
                    Debug.LogWarning("[音效] 找不到音效表 " + SfxLibrary.DefaultAssetPath
                        + "（运行时路径 Resources/" + SfxLibrary.ResourcePath + "），动作音效将静默。"
                        + "请执行菜单「钟声/音效/从素材生成音效库」。");
                }
            }

            if (library == null)
            {
                return null;
            }

            SfxLibrary.SfxClip entry = library.Get(cue);
            if (entry == null)
            {
                if (!missingEntryLogged)
                {
                    missingEntryLogged = true;
                    Debug.LogWarning("[音效] 音效表缺条目：" + cue.ToDisplayName()
                        + "（索引 " + (int)cue + "）。执行「钟声/音效/从素材生成音效库」补全。");
                }

                return null;
            }

            return entry.clip != null ? entry : null;
        }

        private AudioSource RentVoice()
        {
            EnsureVoices();
            if (voices == null || voices.Length == 0)
            {
                return null;
            }

            AudioSource fallback = null;
            float leastRemaining = float.MaxValue;
            for (int i = 0; i < voices.Length; i++)
            {
                AudioSource voice = voices[(cursor + i) % voices.Length];
                if (voice == null)
                {
                    continue;
                }

                if (!voice.isPlaying)
                {
                    cursor = (cursor + i + 1) % voices.Length;
                    return voice;
                }

                float remaining = voice.clip != null
                    ? voice.clip.length / Mathf.Max(0.05f, voice.pitch) - voice.time
                    : 0f;
                if (remaining < leastRemaining)
                {
                    leastRemaining = remaining;
                    fallback = voice;
                }
            }

            return fallback;
        }

        private void EnsureVoices()
        {
            if (voices != null)
            {
                return;
            }

            voices = new AudioSource[VoiceCount];
            for (int i = 0; i < VoiceCount; i++)
            {
                AudioSource voice = gameObject.AddComponent<AudioSource>();
                voice.playOnAwake = false;
                voice.loop = false;
                voice.spatialBlend = 0f;
                voice.bypassEffects = true;
                voice.bypassListenerEffects = true;
                voice.volume = 1f;
                voices[i] = voice;
            }
        }
    }
}
