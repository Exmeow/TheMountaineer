using System.Collections;
using UnityEngine;

namespace TheMountaineer;

internal sealed partial class EndingRoom
{
    private AudioSource medicalMusic = null!, endingMusic = null!;
    private bool medicalStarted;
    private float intervalElapsed, handoffTime;

    private IEnumerator PrepareMusic()
    {
        medicalMusic = gameObject.AddComponent<AudioSource>();
        endingMusic = gameObject.AddComponent<AudioSource>();
        medicalMusic.playOnAwake = endingMusic.playOnAwake = false;
        yield return ExternalAudioLoader.LoadVorbis("Ending/Medical_center.ogg", clip => assets.Add(medicalMusic.clip = clip));
        yield return ExternalAudioLoader.LoadVorbis("Ending/Ending.ogg", clip => assets.Add(endingMusic.clip = clip));
        endingMusic.loop = true;
        endingMusic.ignoreListenerVolume = true;
        endingMusic.volume = 0;
    }

    private void BeginEndingMusic()
    {
        handoffTime = Time.unscaledTime;
        medicalMusic.volume *= AudioListener.volume;
        medicalMusic.ignoreListenerVolume = true;
        endingMusic.Play();
    }

    private void UpdateMusic()
    {
        float music = MusicManager.main.origVolume;
        if (leaving)
        {
            float t = Mathf.Clamp01((Time.unscaledTime - handoffTime) / 5f);
            float angle = Mathf.SmoothStep(0, 1, t) * Mathf.PI * .5f;
            float gain = music * masterVolume;
            endingMusic.volume = gain * Mathf.Sin(angle);
            if (medicalMusic.isPlaying)
            {
                if (t >= 1f) medicalMusic.Stop();
                else medicalMusic.volume = gain * Mathf.Cos(angle);
            }
            return;
        }

        medicalMusic.volume = music;
        if (medicalMusic.isPlaying || AudioListener.pause) return;
        if (!medicalStarted)
        {
            if (wakeSeconds <= 0f) return;
            medicalStarted = true;
        }
        else
        {
            intervalElapsed += Time.unscaledDeltaTime;
            if (intervalElapsed < MusicManager.main.trackInterval) return;
        }
        intervalElapsed = 0;
        medicalMusic.timeSamples = 0;
        medicalMusic.Play();
    }
}
