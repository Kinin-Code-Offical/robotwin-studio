using System;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[api-tempo] Steps asked with a pace keep to the clock over many calls, on a computer whose sleeps are rounded up.</summary>
    public class PaceClockTests
    {
        private double _clock;
        private readonly object _run = new object();

        /// <summary>A computer whose sleeps end at its next tick, 15.6 ms apart.</summary>
        private PaceClock Clock(double tick = 0.0156) => new PaceClock(() => _clock, s => _clock = Math.Ceiling((_clock + s) / tick) * tick);

        /// <summary>Calls of four 5 ms steps, <paramref name="work"/> s of computing each, <paramref name="between"/> s from one to the next; how much of the clock the run made.</summary>
        private double Rate(PaceClock pace, int calls, double work, double between, double speed = 1)
        {
            double time = 0, began = _clock;
            for (int c = 0; c < calls; c++)
            {
                pace.Begin(_run, time, speed);
                for (int s = 0; s < 4; s++)
                {
                    _clock += work / 4;
                    time += 0.005;
                    pace.Wait(0.005, time);
                }

                _clock += between;
            }

            return time / (_clock - began);
        }

        [Theory]
        [InlineData(0.002, 0.003, 1)]
        [InlineData(0.012, 0.007, 1)]
        [InlineData(0.002, 0.001, 2)]
        [InlineData(0.002, 0.003, 0.5)]
        public void CallsThatFollowOneAnotherKeepOneClock(double work, double between, double speed) => Assert.InRange(Rate(Clock(), 300, work, between, speed) / speed, 0.99, 1.005);

        [Fact]
        public void WhatTheRunCannotKeepUpWithIsNotOwedForEver()
        {
            var pace = Clock();
            Assert.InRange(Rate(pace, 200, 0.04, 0), 0.49, 0.51);   // twice too slow for four seconds
            double time = 200 * 0.02, began = _clock;
            for (int c = 0; c < 100; c++)
            {
                pace.Begin(_run, time, 1);
                _clock += 0.001;
                time += 0.02;
                pace.Wait(0.02, time);
            }

            Assert.InRange(_clock - began, 2 - PaceClock.Owed - 0.02, 2 - PaceClock.Owed + 0.04);
        }

        /// <summary>A caller that stayed away, another run and a time set back start the clock anew: none of them is hurried after.</summary>
        [Fact]
        public void AnotherStartIsAnotherClock()
        {
            var pace = Clock(0.0001);
            double Took(object run, double time, double speed = 1)
            {
                double began = _clock;
                pace.Begin(run, time, speed);
                pace.Wait(0.1, time + 0.1);
                return _clock - began;
            }

            Assert.InRange(Took(_run, 0), 0.0999, 0.1002);
            _clock += 0.06;
            Assert.InRange(Took(_run, 0.1), 0.0399, 0.0402);   // made up for
            _clock += 3;
            Assert.InRange(Took(_run, 0.2), 0.0999, 0.1002);
            _clock += 0.06;
            Assert.InRange(Took(new object(), 0.3), 0.0999, 0.1002);
            _clock += 0.06;
            Assert.InRange(Took(_run, 0), 0.0999, 0.1002);
            _clock += 0.06;
            Assert.InRange(Took(_run, 0.1, 2), 0.0499, 0.0502);
        }
    }
}
