using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [d1-4] A body's acceleration as an accelerometer on it reads it, from a velocity that changes only when the
    /// mechanics take a step: the change over the mechanics' own step, held until the next one. The vehicle's MPU-6050 was
    /// fed the change over each lockstep slice (50 µs with firmware) while the mechanics move in whole 1 ms steps: 0 in 19
    /// slices of 20, twenty times the acceleration in the twentieth, so a sketch read either nothing or a spike.
    /// </summary>
    public sealed class StepAcceleration
    {
        private Vec3 _lastVelocity, _acceleration;
        private double _lastTime;

        /// <summary>The acceleration (m/s²) at the mechanics' time <paramref name="time"/> with the body's <paramref name="velocity"/>.</summary>
        public Vec3 Update(Vec3 velocity, double time)
        {
            if (time > _lastTime)
            {
                _acceleration = (velocity - _lastVelocity) / (time - _lastTime);
                _lastVelocity = velocity;
                _lastTime = time;
            }

            return _acceleration;
        }

        public void Reset()
        {
            _lastVelocity = _acceleration = Vec3.Zero;
            _lastTime = 0;
        }
    }
}
