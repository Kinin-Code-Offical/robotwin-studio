using System.Collections.Generic;
using RobotTwin.CoreSim.Firmware.Debug;

namespace RobotTwin.CoreSim.Firmware.Xtensa
{
    public sealed partial class Esp32Soc
    {
        // ================================================================ [rom-yazma] the ROM's open, read, write and close
        //
        // newlib's four calls are in the mask ROM. There they ask the firmware for the task's reent structure and go on to its
        // own _open_r, _read_r, _write_r, _close_r (ESP-IDF's file system layer) through a table the firmware gives the ROM.
        // Without the ROM's image the emulator makes the same two calls; until 0.15.13 it said -1, so nothing that writes to a
        // socket through write() reached the network: mbedTLS does, and with it HTTPS and MQTT over TLS.

        /// <summary>Where __getreent returns to: a mask ROM address no function uses.</summary>
        private const uint SyscallReentReturn = 0x4006FF60;

        private uint _getReent;

        /// <summary>The calls waiting for their task's reent structure, by the caller's stack pointer: a task switch may come between.</summary>
        private readonly Dictionary<uint, (uint Target, int CallInc, uint Back, uint A, uint B, uint C)> _syscalls =
            new Dictionary<uint, (uint, int, uint, uint, uint, uint)>();

        private void BindSyscalls(ElfImage elf)
        {
            _syscalls.Clear();
            _getReent = 0;
            if (_romCode != null) return;   // the ROM's own code runs
            var targets = new Dictionary<string, uint>();
            foreach (var symbol in elf.Symbols)
            {
                if (symbol.Value < IramBase || symbol.Value >= IromEnd) continue;
                if (symbol.Name == "__getreent") _getReent = symbol.Value;
                else if (symbol.Name is "_open_r" or "_read_r" or "_write_r" or "_close_r") targets[symbol.Name] = symbol.Value;
            }

            foreach (var name in new[] { "open", "read", "write", "close" })
            {
                uint target = _getReent != 0 && targets.TryGetValue("_" + name + "_r", out uint at) ? at : 0;
                Rom(name, c => target == 0 || c.CallInc is 0 or 3 ? Return(c, unchecked((uint)-1)) : StartSyscall(c, target));
            }
        }

        private bool StartSyscall(XtensaCore c, uint target)
        {
            int n = c.CallInc;
            _syscalls[c.A(1)] = (target, n, c.A(n * 4), c.Argument(0), c.Argument(1), c.Argument(2));
            c.SetA(n * 4, ((uint)n << 30) | (SyscallReentReturn & 0x3FFFFFFF));
            c.Pc = _getReent;
            return true;
        }

        /// <summary>The reent structure is known: on to the firmware's function, which returns to the first caller itself.</summary>
        private bool ResumeSyscall(XtensaCore c)
        {
            if (!_syscalls.Remove(c.A(1), out var call)) return false;
            int at = call.CallInc * 4;
            uint reent = c.A(at + 2);
            c.SetA(at, call.Back);
            c.SetA(at + 2, reent);
            c.SetA(at + 3, call.A);
            c.SetA(at + 4, call.B);
            c.SetA(at + 5, call.C);
            c.Ps = (c.Ps & ~0x30000u) | ((uint)call.CallInc << 16);
            c.Pc = call.Target;
            return true;
        }
    }
}
