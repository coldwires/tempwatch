// When a reading starts and ends a danger event. No I/O here, so the tests run on any OS.
using System;

namespace Tempwatch
{
    public enum DangerChange { None, Over, BackBelow }

    public sealed class DangerTracker
    {
        public const double Hysteresis = 5;
        // A warning waits until an event has lasted this long: a short boost spike to the line is
        // normal, half a minute there means the cooling is not keeping up. The log does not wait.
        public const double SustainSeconds = 30;
        readonly double danger;

        public DangerTracker(double danger) { this.danger = danger; }

        public double Danger => danger;

        public bool Sustained(DateTime now) => IsOver && (now - Start).TotalSeconds >= SustainSeconds;

        public bool IsOver { get; private set; }
        public DateTime Start { get; private set; }
        public double Peak { get; private set; }

        // Over at the danger point, back below only once 5 C under it, so a reading that hovers
        // around the line is one event, not dozens.
        public DangerChange Update(double c, DateTime now)
        {
            if (c >= danger)
            {
                if (!IsOver)
                {
                    IsOver = true; Start = now; Peak = c;
                    return DangerChange.Over;
                }
                if (c > Peak) Peak = c;
                return DangerChange.None;
            }
            if (IsOver && c < danger - Hysteresis)
            {
                IsOver = false;
                return DangerChange.BackBelow;
            }
            return DangerChange.None;
        }
    }
}
