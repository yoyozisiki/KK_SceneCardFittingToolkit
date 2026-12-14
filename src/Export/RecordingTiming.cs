using System;

namespace KKPEHeightLock
{
    internal readonly struct RecordingTiming
    {
        internal readonly float TimelineSeconds, ContentSeconds, TotalSeconds, Step;
        internal readonly int Frames;
        internal readonly bool Loop;

        internal RecordingTiming(float duration, float speed, int fps, float minimum, float padding)
        {
            bool animated = duration > .01f;
            float rate = animated ? Math.Max(.1f, Math.Min(4f, speed)) : 1f;
            TimelineSeconds = animated ? duration / rate : 0f;
            ContentSeconds = Math.Max(TimelineSeconds, minimum);
            TotalSeconds = ContentSeconds + padding;
            Loop = animated && TimelineSeconds < minimum - .001f;
            Frames = Math.Max(1, (int)Math.Round(TotalSeconds * fps));
            Step = rate / Math.Max(1, fps);
        }
    }
}
