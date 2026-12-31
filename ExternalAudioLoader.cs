using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace TheMountaineer;

internal static class ExternalAudioLoader
{
    private static readonly string AudioRoot = Path.Combine(Plugin.Directory, "Audio");

    internal static IEnumerator LoadVorbis(string relativePath, Action<AudioClip> store)
    {
        var url = new Uri(Path.Combine(AudioRoot, relativePath)).AbsoluteUri;
        using var request = UnityWebRequestMultimedia.GetAudioClip(url, AudioType.OGGVORBIS);
        yield return request.SendWebRequest();
        if (request.result != UnityWebRequest.Result.Success)
            throw new InvalidDataException($"{relativePath}: {request.error}");
        var clip = DownloadHandlerAudioClip.GetContent(request);
        clip.name = Path.GetFileNameWithoutExtension(relativePath);
        clip.hideFlags = HideFlags.DontSave;
        store(clip);
    }

    internal static AudioClip? TryLoadWav(string relativePath)
    {
        string fullPath = Path.Combine(AudioRoot, relativePath);
        if (!File.Exists(fullPath))
        {
            Plugin.Log.LogWarning($"未找到外部音频文件：{fullPath}");
            return null;
        }

        try
        {
            using var stream = File.OpenRead(fullPath);
            using var reader = new BinaryReader(stream);
            if (stream.Length < 44 || ReadTag(reader) != "RIFF")
                throw new InvalidDataException("Not a RIFF file.");
            reader.ReadInt32();
            if (ReadTag(reader) != "WAVE")
                throw new InvalidDataException("Not a WAVE file.");

            ushort audioFormat = 0, channels = 0, bitsPerSample = 0;
            int sampleRate = 0;
            byte[]? pcmBytes = null;

            while (stream.Position + 8 <= stream.Length)
            {
                string chunkId = ReadTag(reader);
                int chunkSize = reader.ReadInt32();
                if (chunkSize < 0 || stream.Position + chunkSize > stream.Length)
                    throw new InvalidDataException($"Invalid WAVE chunk '{chunkId}' size {chunkSize}.");

                long nextPos = stream.Position + chunkSize + (chunkSize & 1);
                if (chunkId == "fmt ")
                {
                    if (chunkSize < 16) throw new InvalidDataException("Short fmt chunk.");
                    audioFormat = reader.ReadUInt16();
                    channels = reader.ReadUInt16();
                    sampleRate = reader.ReadInt32();
                    reader.ReadInt32();
                    reader.ReadUInt16();
                    bitsPerSample = reader.ReadUInt16();
                }
                else if (chunkId == "data")
                {
                    pcmBytes = reader.ReadBytes(chunkSize);
                }

                stream.Position = Math.Min(nextPos, stream.Length);
            }

            if (audioFormat != 1 || bitsPerSample != 16 || channels is < 1 or > 2 || sampleRate <= 0 || pcmBytes == null)
                throw new InvalidDataException($"Unsupported WAV format (fmt={audioFormat}, ch={channels}, bits={bitsPerSample}, rate={sampleRate}).");

            int totalSamples = pcmBytes.Length / 2;
            int frameCount = totalSamples / channels;
            var samples = new float[totalSamples];
            for (int i = 0; i < totalSamples; ++i)
            {
                short sample = (short)(pcmBytes[i * 2] | (pcmBytes[i * 2 + 1] << 8));
                samples[i] = sample / 32768f;
            }

            var clip = AudioClip.Create(Path.GetFileNameWithoutExtension(relativePath), frameCount, channels, sampleRate, false);
            clip.hideFlags = HideFlags.DontSave;
            if (!clip.SetData(samples, 0))
            {
                UnityEngine.Object.Destroy(clip);
                throw new InvalidOperationException("AudioClip.SetData returned false.");
            }

            return clip;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"加载外部音频失败 ({relativePath})：{ex.Message}");
            return null;
        }
    }

    private static string ReadTag(BinaryReader reader)
    {
        byte[] bytes = reader.ReadBytes(4);
        if (bytes.Length < 4) return string.Empty;
        return new string(new[] { (char)bytes[0], (char)bytes[1], (char)bytes[2], (char)bytes[3] });
    }
}
