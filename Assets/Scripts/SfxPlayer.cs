using UnityEngine;
using UnityEngine.Audio;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// Проигрывание одиночных SFX через группу AudioMixer (в отличие от AudioSource.PlayClipAtPoint,
    /// который не умеет назначать выходную группу микшера — а громкость SFX регулируется ползунком).
    /// </summary>
    public static class SfxPlayer
    {
        /// <param name="clip">Клип. Если null — ничего не происходит.</param>
        /// <param name="position">Мировая позиция источника звука.</param>
        /// <param name="mixerGroup">Группа микшера (обычно SFX).</param>
        /// <param name="volume">Громкость 0..1.</param>
        /// <param name="spatialBlend">0 = 2D, 1 = полностью 3D.</param>
        public static AudioSource PlayAt(AudioClip clip, Vector3 position, AudioMixerGroup mixerGroup,
            float volume = 1f, float spatialBlend = 0.7f)
        {
            if (clip == null)
            {
                return null;
            }

            var go = new GameObject($"SFX_{clip.name}");
            go.transform.position = position;

            var source = go.AddComponent<AudioSource>();
            source.clip = clip;
            source.volume = Mathf.Clamp01(volume);
            source.spatialBlend = Mathf.Clamp01(spatialBlend);
            source.outputAudioMixerGroup = mixerGroup;
            source.playOnAwake = false;
            source.loop = false;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 1f;
            source.maxDistance = 15f;
            source.Play();

            float lifetime = clip.length / Mathf.Max(0.01f, Mathf.Abs(source.pitch)) + 0.1f;
            Object.Destroy(go, lifetime);
            return source;
        }
    }
}
