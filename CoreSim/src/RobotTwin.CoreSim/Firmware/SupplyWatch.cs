using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Firmware
{
    /// <summary>A module whose chips forget what they were told when their supply goes: a display its picture, a sensor its settings.</summary>
    public interface ISuppliedDevice
    {
        /// <summary>Whether the module has its supply; when it goes the chips start over from their power-on state.</summary>
        bool Supplied { get; set; }
    }

    /// <summary>The modules on a run's I²C and SPI buses with their supplies, looked at after every slice.</summary>
    public sealed class SupplyWatch
    {
        private readonly List<(ISuppliedDevice Device, Func<bool> Powered)> _modules = new List<(ISuppliedDevice, Func<bool>)>();

        /// <summary>Follows <paramref name="device"/>, without its supply until the first look; a device that keeps nothing is left out.</summary>
        public void Add(object device, Func<bool> powered)
        {
            if (device is not ISuppliedDevice module) return;
            module.Supplied = false;
            _modules.Add((module, powered));
        }

        public void Clear() => _modules.Clear();

        public void Look()
        {
            for (int i = 0; i < _modules.Count; i++)
            {
                var (device, powered) = _modules[i];
                bool on = powered();
                if (on != device.Supplied) device.Supplied = on;
            }
        }
    }
}
