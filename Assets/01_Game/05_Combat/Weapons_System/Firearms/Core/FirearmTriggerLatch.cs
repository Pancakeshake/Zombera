// Frame-stream trigger latch: a press is the leading edge of the held stream, not a held frame.
namespace Zombera.Combat.Firearms
{
    /// <summary>
    /// Turns the per-frame held state of a direct-controlled trigger into one press per pull.
    /// Pressed means held now and no call on the immediately previous frame: direct control calls
    /// every frame while held and stops calling on release, so a frame gap starts a new press.
    /// </summary>
    public struct FirearmTriggerLatch
    {
        private int _lastFrame;
        private bool _hasFrame;

        /// <summary>
        /// True only on the first held call of a pull; every following held frame is false.
        /// A call with <paramref name="held"/> false is never a press and arms the next held call.
        /// </summary>
        public bool Update(bool held, int frame)
        {
            if (!held)
            {
                _hasFrame = false;
                return false;
            }

            var pressed = !_hasFrame || frame - _lastFrame > 1;
            _lastFrame = frame;
            _hasFrame = true;
            return pressed;
        }

        /// <summary>Forgets the call stream so the next held call counts as a fresh press.</summary>
        public void Reset()
        {
            _lastFrame = 0;
            _hasFrame = false;
        }
    }
}
