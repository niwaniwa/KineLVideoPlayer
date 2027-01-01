namespace Kinel.VideoPlayer.V3.Core.Playback
{
    /// <summary>
    /// サーバー時刻と再生位置を秒単位で変換する。速度は正の値を前提とする。
    /// </summary>
    public static class KinelPlaybackClock
    {
        public static float GetPosition(double now, double startTime, float speed, float offset)
        {
            // 時刻差は double で求め、端末ごとのオフセットは速度を掛けた後に加える。
            return (float)(now - startTime) * speed + offset;
        }

        public static double GetStartTime(double now, float position, float speed)
        {
            return now - position / speed;
        }
    }
}
