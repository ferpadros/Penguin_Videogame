using UnityEngine;

public sealed class GameplayAudio : MonoBehaviour
{
    [SerializeField] private AudioClip call;
    [SerializeField] private AudioClip movement;
    [SerializeField] private AudioClip splash;
    [SerializeField, Range(0f, 1f)] private float callVolume = 0.5f;
    [SerializeField, Range(0f, 1f)] private float movementVolume = 0.22f;

    private AudioSource effectsSource;
    private AudioSource movementSource;
    private float nextCallTime;

    void Awake()
    {
        effectsSource = CreateSource();
        if (movement != null)
        {
            movementSource = CreateSource();
            movementSource.clip = movement;
            movementSource.loop = true;
            movementSource.volume = movementVolume;
        }
    }

    private AudioSource CreateSource()
    {
        AudioSource source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0.45f;
        source.dopplerLevel = 0f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = 12f;
        source.maxDistance = 110f;
        return source;
    }

    public void PlayCall()
    {
        if (!isActiveAndEnabled || AudioListener.pause || call == null || Time.unscaledTime < nextCallTime) return;

        effectsSource.PlayOneShot(call, callVolume);
        nextCallTime = Time.unscaledTime + call.length;
    }

    public void PlaySplash(bool enteringWater)
    {
        if (isActiveAndEnabled && !AudioListener.pause && splash != null)
            effectsSource.PlayOneShot(splash, enteringWater ? 0.45f : 0.3f);
    }

    public void SetMoving(bool moving)
    {
        if (movementSource == null || !isActiveAndEnabled || AudioListener.pause) return;
        if (moving && !movementSource.isPlaying) movementSource.Play();
        if (!moving && movementSource.isPlaying) movementSource.Stop();
    }

    void OnDisable()
    {
        if (movementSource != null) movementSource.Stop();
        if (effectsSource != null) effectsSource.Stop();
        nextCallTime = 0f;
    }
}
