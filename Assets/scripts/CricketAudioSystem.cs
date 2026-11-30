using UnityEngine;

/// <summary>
/// High-fidelity 3D audio synthesizer for cricket sound effects.
/// Generates realistic procedural waveforms (wood on leather bat crack,
/// edge snick, ball bounce thud, stumps wooden clatter, and crowd cheering)
/// without requiring external audio assets.
/// </summary>
public class CricketAudioSystem : MonoBehaviour
{
    public static CricketAudioSystem Instance { get; private set; }

    AudioSource sfxSource;
    AudioSource crowdSource;

    AudioClip batCrackClip;
    AudioClip edgeSnickClip;
    AudioClip ballBounceClip;
    AudioClip stumpsClatterClip;
    AudioClip crowdCheerClip;
    AudioClip umpireCallClip;

    void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }

        sfxSource = gameObject.AddComponent<AudioSource>();
        sfxSource.spatialBlend = 0.5f;
        sfxSource.playOnAwake = false;

        crowdSource = gameObject.AddComponent<AudioSource>();
        crowdSource.spatialBlend = 0f;
        crowdSource.playOnAwake = false;

        GenerateClips();
    }

    void GenerateClips()
    {
        batCrackClip = CreateBatCrackClip();
        edgeSnickClip = CreateEdgeSnickClip();
        ballBounceClip = CreateBallBounceClip();
        stumpsClatterClip = CreateStumpsClatterClip();
        crowdCheerClip = CreateCrowdCheerClip();
        umpireCallClip = CreateUmpireCallClip();
    }

    // 1. Sweet spot bat crack: crisp wooden transient + body resonance
    AudioClip CreateBatCrackClip()
    {
        int sampleRate = 44100;
        float duration = 0.22f;
        int sampleCount = (int)(sampleRate * duration);
        float[] samples = new float[sampleCount];

        for (int i = 0; i < sampleCount; i++)
        {
            float t = (float)i / sampleRate;
            float env = Mathf.Exp(-t * 32f); // fast decay
            // Wood resonant fundamentals (~850Hz & ~1750Hz) + noise burst
            float f1 = Mathf.Sin(2f * Mathf.PI * 880f * t);
            float f2 = Mathf.Sin(2f * Mathf.PI * 1820f * t) * 0.6f;
            float click = (Random.value * 2f - 1f) * Mathf.Exp(-t * 120f) * 1.5f;
            samples[i] = (f1 + f2 + click) * env * 0.9f;
        }

        AudioClip clip = AudioClip.Create("BatCrack", sampleCount, 1, sampleRate, false);
        clip.SetData(samples, 0);
        return clip;
    }

    // 2. Bat edge snick: sharp thin high-pitch tick
    AudioClip CreateEdgeSnickClip()
    {
        int sampleRate = 44100;
        float duration = 0.12f;
        int sampleCount = (int)(sampleRate * duration);
        float[] samples = new float[sampleCount];

        for (int i = 0; i < sampleCount; i++)
        {
            float t = (float)i / sampleRate;
            float env = Mathf.Exp(-t * 55f);
            float tick = Mathf.Sin(2f * Mathf.PI * 3400f * t) * 0.7f + (Random.value * 2f - 1f) * 0.5f;
            samples[i] = tick * env * 0.7f;
        }

        AudioClip clip = AudioClip.Create("EdgeSnick", sampleCount, 1, sampleRate, false);
        clip.SetData(samples, 0);
        return clip;
    }

    // 3. Turf pitch bounce: deep dull leather thud
    AudioClip CreateBallBounceClip()
    {
        int sampleRate = 44100;
        float duration = 0.15f;
        int sampleCount = (int)(sampleRate * duration);
        float[] samples = new float[sampleCount];

        for (int i = 0; i < sampleCount; i++)
        {
            float t = (float)i / sampleRate;
            float env = Mathf.Exp(-t * 40f);
            float thud = Mathf.Sin(2f * Mathf.PI * 160f * (1f - t * 2f) * t);
            samples[i] = thud * env * 0.8f;
        }

        AudioClip clip = AudioClip.Create("BallBounce", sampleCount, 1, sampleRate, false);
        clip.SetData(samples, 0);
        return clip;
    }

    // 4. Stumps & Bails clatter: multiple tumbling wooden impacts
    AudioClip CreateStumpsClatterClip()
    {
        int sampleRate = 44100;
        float duration = 0.75f;
        int sampleCount = (int)(sampleRate * duration);
        float[] samples = new float[sampleCount];

        for (int i = 0; i < sampleCount; i++)
        {
            float t = (float)i / sampleRate;
            float total = 0f;
            // 3 staggered stump strikes
            float[] times = { 0.0f, 0.04f, 0.09f, 0.16f, 0.28f };
            float[] freqs = { 650f, 1150f, 820f, 1400f, 950f };
            for (int k = 0; k < times.Length; k++)
            {
                if (t >= times[k])
                {
                    float dt = t - times[k];
                    float env = Mathf.Exp(-dt * 30f);
                    float click = (Random.value * 2f - 1f) * Mathf.Exp(-dt * 90f);
                    float wood = Mathf.Sin(2f * Mathf.PI * freqs[k] * dt);
                    total += (wood + click * 0.8f) * env;
                }
            }
            samples[i] = Mathf.Clamp(total * 0.45f, -1f, 1f);
        }

        AudioClip clip = AudioClip.Create("StumpsClatter", sampleCount, 1, sampleRate, false);
        clip.SetData(samples, 0);
        return clip;
    }

    // 5. Stadium crowd roaring cheer
    AudioClip CreateCrowdCheerClip()
    {
        int sampleRate = 22050;
        float duration = 3.5f;
        int sampleCount = (int)(sampleRate * duration);
        float[] samples = new float[sampleCount];

        float filter = 0f;
        for (int i = 0; i < sampleCount; i++)
        {
            float t = (float)i / sampleRate;
            // Swell up, hold, fade down
            float env = Mathf.Sin(Mathf.Clamp01(t / duration) * Mathf.PI);
            float noise = Random.value * 2f - 1f;
            // Low-pass filter for roar timbre
            filter = Mathf.Lerp(filter, noise, 0.12f);
            samples[i] = filter * env * 0.85f;
        }

        AudioClip clip = AudioClip.Create("CrowdCheer", sampleCount, 1, sampleRate, false);
        clip.SetData(samples, 0);
        return clip;
    }

    // 6. Umpire acoustic call alert
    AudioClip CreateUmpireCallClip()
    {
        int sampleRate = 44100;
        float duration = 0.35f;
        int sampleCount = (int)(sampleRate * duration);
        float[] samples = new float[sampleCount];

        for (int i = 0; i < sampleCount; i++)
        {
            float t = (float)i / sampleRate;
            float env = Mathf.Sin(Mathf.Clamp01(t / duration) * Mathf.PI);
            float f = 520f + Mathf.Sin(2f * Mathf.PI * 4f * t) * 40f;
            samples[i] = Mathf.Sin(2f * Mathf.PI * f * t) * env * 0.6f;
        }

        AudioClip clip = AudioClip.Create("UmpireCall", sampleCount, 1, sampleRate, false);
        clip.SetData(samples, 0);
        return clip;
    }

    // Public API for triggering sounds
    public void PlayBatCrack(Vector3 pos, float volume = 1f)
    {
        if (sfxSource != null && batCrackClip != null)
        {
            transform.position = pos;
            sfxSource.pitch = Random.Range(0.96f, 1.04f);
            sfxSource.PlayOneShot(batCrackClip, volume);
        }
    }

    public void PlayEdgeSnick(Vector3 pos, float volume = 0.8f)
    {
        if (sfxSource != null && edgeSnickClip != null)
        {
            transform.position = pos;
            sfxSource.pitch = Random.Range(0.98f, 1.06f);
            sfxSource.PlayOneShot(edgeSnickClip, volume);
        }
    }

    public void PlayPitchBounce(Vector3 pos, float volume = 0.7f)
    {
        if (sfxSource != null && ballBounceClip != null)
        {
            transform.position = pos;
            sfxSource.pitch = Random.Range(0.95f, 1.05f);
            sfxSource.PlayOneShot(ballBounceClip, volume);
        }
    }

    public void PlayStumpsHit(Vector3 pos, float volume = 1f)
    {
        if (sfxSource != null && stumpsClatterClip != null)
        {
            transform.position = pos;
            sfxSource.pitch = Random.Range(0.97f, 1.03f);
            sfxSource.PlayOneShot(stumpsClatterClip, volume);
        }
        PlayCrowdCheer(0.9f);
    }

    public void PlayCrowdCheer(float volume = 0.8f)
    {
        if (crowdSource != null && crowdCheerClip != null)
        {
            crowdSource.volume = volume;
            crowdSource.PlayOneShot(crowdCheerClip, volume);
        }
    }

    public void PlayUmpireCall()
    {
        if (sfxSource != null && umpireCallClip != null)
        {
            sfxSource.PlayOneShot(umpireCallClip, 0.75f);
        }
    }
}

