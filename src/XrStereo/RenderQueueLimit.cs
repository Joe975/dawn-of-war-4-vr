using UnityEngine;

namespace DawnOfWar4Vr.XrStereo;

// A reversible D3D11 pacing experiment. Keep Unity's own value unless
// explicitly requested. Never restore over a newer external setting.
internal sealed class RenderQueueLimit
{
    int saved;
    int applied;

    public void Update(bool active, int requested)
    {
        int next = active && requested is >= 1 and <= 3 ? requested : 0;
        if (next == applied) return;
        int current = QualitySettings.maxQueuedFrames;
        if (next == 0)
        {
            if (current == applied) QualitySettings.maxQueuedFrames = saved;
        }
        else
        {
            if (applied == 0 || current != applied) saved = current;
            QualitySettings.maxQueuedFrames = next;
        }
        applied = next;
    }
}
