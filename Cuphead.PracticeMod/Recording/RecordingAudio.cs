using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Recording;

// Listener tap only. No Unity calls, locks, allocations or writes to the
// game's samples on the mixer thread. Single writer, single reader.
internal sealed class RecordingAudio : MonoBehaviour {
    internal volatile AudioRing Target;
    private void OnAudioFilterRead(float[] data, int channels) => Target?.Push(data, channels);
}
