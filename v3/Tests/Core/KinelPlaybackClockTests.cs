using Kinel.VideoPlayer.V3.Core.Playback;
using NUnit.Framework;

namespace Kinel.VideoPlayer.V3.Core.Tests
{
    public class KinelPlaybackClockTests
    {
        private const double ToleranceSeconds = 0.001;

        [Test]
        public void GetStartTime_UsesNewSpeedToPreservePosition()
        {
            double startTime = KinelPlaybackClock.GetStartTime(1000d, 60f, 0.5f);

            Assert.That(startTime, Is.EqualTo(880d).Within(ToleranceSeconds));
        }

        [TestCase(1000d, 60f)]
        [TestCase(1004d, 62f)]
        public void GetPosition_TracksPlaybackAfterSpeedChange(double now, float expected)
        {
            float position = KinelPlaybackClock.GetPosition(now, 880d, 0.5f, 0f);

            Assert.That(position, Is.EqualTo(expected).Within(ToleranceSeconds));
        }

        [TestCase(-0.5f, 61.5f)]
        [TestCase(0.5f, 62.5f)]
        public void GetPosition_AddsLocalOffsetAfterApplyingSpeed(float offset, float expected)
        {
            float position = KinelPlaybackClock.GetPosition(1004d, 880d, 0.5f, offset);

            Assert.That(position, Is.EqualTo(expected).Within(ToleranceSeconds));
        }

        [Test]
        public void GetPosition_LeavesNegativePositionUnclamped()
        {
            float position = KinelPlaybackClock.GetPosition(1000d, 1000d, 1f, -0.5f);

            Assert.That(position, Is.EqualTo(-0.5f).Within(ToleranceSeconds));
        }

        [TestCase(0.25f)]
        [TestCase(0.5f)]
        [TestCase(1f)]
        [TestCase(1.5f)]
        [TestCase(2f)]
        public void GetPosition_RestoresPositionFromStartTime(float speed)
        {
            double startTime = KinelPlaybackClock.GetStartTime(1000d, 63.5f, speed);
            float position = KinelPlaybackClock.GetPosition(1000d, startTime, speed, 0f);

            Assert.That(position, Is.EqualTo(63.5f).Within(ToleranceSeconds));
        }

        [Test]
        public void GetPosition_PreservesSubsecondDifferenceAtLargeServerTimes()
        {
            float position = KinelPlaybackClock.GetPosition(1_000_000_000.25d, 1_000_000_000d, 2f, 0f);

            Assert.That(position, Is.EqualTo(0.5f).Within(ToleranceSeconds));
        }
    }
}
