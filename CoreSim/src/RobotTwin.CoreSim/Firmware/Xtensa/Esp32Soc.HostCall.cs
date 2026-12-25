using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Firmware.Debug;

namespace RobotTwin.CoreSim.Firmware.Xtensa
{
    public sealed partial class Esp32Soc
    {
        // ================================================================ calling the firmware's own functions
        //
        // What the chip's closed drivers do from their own tasks (the Wi-Fi driver posting an event, handing a received
        // frame to the network stack, the Bluetooth controller a packet to its host) the emulator does by calling the
        // firmware's functions itself, from a task like theirs: "wifi", priority 23 on core 0. [surucu-gorevi] Such a call may
        // block (lwIP's core lock, a sketch's callback printing on a busy port) and the others run on meanwhile; the idle
        // task, which made these calls before, may never block: with it waiting FreeRTOS found nothing to run and reset the chip.
        //
        // The task's body is not in the firmware: its address is a mask ROM one the ROM traps. There the emulator makes the
        // call the body would make (CALLn as the task's own call, a return address the ROM traps too) and lets it run like any
        // code: interrupts, task switches, window exceptions and all. With no call waiting the task sleeps on its notification.
        // The idle task's hook, which runs whenever a core has nothing else to do, makes the task and wakes it: calls that do
        // not block. Firmware without FreeRTOS's notifications has the calls made there, one at a time, as well as it can be.

        /// <summary>Where a call made from the idle task returns to: a mask ROM address no function uses.</summary>
        public const uint HostCallReturn = 0x4006FF00;

        /// <summary>The driver task's body, and where a call it made returns to.</summary>
        private const uint DriverTaskEntry = 0x4006FF40, DriverTaskReturn = 0x4006FF50;

        private const uint DriverTaskStack = 6656, DriverTaskPriority = 23;   // the chip's "wifi" task

        private sealed class HostCall
        {
            public uint Function;
            public uint[] Args = Array.Empty<uint>();
            public Action<uint>? Done;

            /// <summary>The core whose idle task makes the call when there is no driver task (null: either).</summary>
            public XtensaCore? Core;
        }

        private readonly Queue<HostCall> _hostCalls = new Queue<HostCall>();

        // the idle task's call under way
        private HostCall? _idleCall;
        private XtensaCore? _idleCallCore;
        private readonly uint[] _idleSaved = new uint[12];
        private uint _idleResume, _idleCallInc, _idleStack, _idleStackWord;

        // the driver task: its call under way (null: asleep, or not begun)
        private HostCall? _driverCall;
        private uint _driverCallInc;
        private uint _taskCreate, _taskNotify, _taskWait, _driverMalloc;
        private uint _driverScratch;   // its name and, at 16, its handle, in the firmware's heap
        private bool _driverMade, _driverAsleep, _driverWoken;

        /// <summary>The address of the idle task's hook, once the ELF named it (0: none, calls never run).</summary>
        private uint _idleHook;

        /// <summary>Calls the firmware's function at <paramref name="function"/> with up to six arguments, from the drivers' task; <paramref name="done"/> gets its result.</summary>
        public void CallFirmware(uint function, Action<uint>? done, params uint[] args) => CallFirmwareOn(null, function, done, args);

        /// <summary>
        /// As <see cref="CallFirmware"/>, from <paramref name="core"/>'s idle task when the firmware has no driver task: the core a
        /// closed driver's own task is pinned to (the Bluetooth controller's is core 0, with Bluedroid's), so that a call that
        /// wakes a task pinned there lets it run at once and the next call finds its queue drained.
        /// </summary>
        public void CallFirmwareOn(XtensaCore? core, uint function, Action<uint>? done, params uint[] args)
        {
            if (args.Length > 6) throw new ArgumentException("En çok altı bağımsız değişken.", nameof(args));
            _hostCalls.Enqueue(new HostCall { Function = function, Args = args, Done = done, Core = core });
        }

        /// <summary>Calls waiting for an idle core, plus the one under way.</summary>
        public int PendingFirmwareCalls => _hostCalls.Count + (_idleCall != null || (_driverCall != null && !_driverAsleep) ? 1 : 0);

        private void BindHostCalls(ElfImage elf)
        {
            _hostCalls.Clear();
            _idleCall = _driverCall = null;
            _idleCallCore = null;
            _idleHook = _taskCreate = _taskNotify = _taskWait = _driverMalloc = _driverScratch = 0;
            _driverMade = _driverAsleep = _driverWoken = false;
            foreach (var symbol in elf.Symbols)
            {
                if (symbol.Value < IramBase || symbol.Value >= IromEnd) continue;
                switch (symbol.Name)
                {
                    case "xTaskCreatePinnedToCore": _taskCreate = symbol.Value; break;
                    case "xTaskGenericNotify": _taskNotify = symbol.Value; break;
                    case "ulTaskGenericNotifyTake": _taskWait = symbol.Value; break;
                    case "malloc": _driverMalloc = symbol.Value; break;
                    case "esp_vApplicationIdleHook":
                        _idleHook = symbol.Value;
                        foreach (var core in new[] { Pro, App }) core.AddAppTrap(symbol.Value, ServeIdleHook);
                        break;
                }
            }

            if (_taskNotify == 0 || _taskWait == 0 || _driverMalloc == 0) _taskCreate = 0;
        }

        // ---------------------------------------------------------------- the idle task

        /// <summary>The idle hook's entry: start what the idle task has to do, if anything (false runs the hook itself).</summary>
        private bool ServeIdleHook(XtensaCore c)
        {
            if (_idleCall != null) return false;
            int n = c.CallInc;
            if (n == 0) return false;   // a CALL0 caller (not the idle task's windowed call): leave it
            var call = IdleErrand(c);
            if (call == null) return false;
            _idleCallCore = c;
            _idleResume = c.Pc;
            _idleCallInc = (uint)n;
            for (int i = n * 4; i < 16; i++) _idleSaved[i - n * 4] = c.A(i);
            _idleStack = c.A(1);
            _idleStackWord = Read32(_idleStack);   // a seventh argument goes there
            _idleCall = call;
            StartHostCall(c, call, n, HostCallReturn);
            return true;
        }

        /// <summary>With calls waiting: the driver task is made and woken; without one, the next call itself.</summary>
        private HostCall? IdleErrand(XtensaCore c)
        {
            if (_hostCalls.Count == 0) return null;
            if (_taskCreate == 0)
            {
                if (_hostCalls.Peek().Core is { } pinned && pinned != c) return null;   // the other core's idle task makes it
                return _hostCalls.Dequeue();
            }

            if (_driverScratch == 0)
            {
                return new HostCall
                {
                    Function = _driverMalloc,
                    Args = new uint[] { 24 },
                    Done = p =>
                    {
                        _driverScratch = p;
                        if (p == 0) _taskCreate = 0;   // no heap left
                        else for (int i = 0; i < 5; i++) Write8(p + (uint)i, (byte)(i < 4 ? "wifi"[i] : 0));
                    }
                };
            }

            if (!_driverMade)
            {
                _driverMade = true;
                return new HostCall
                {
                    Function = _taskCreate,
                    Args = new[] { DriverTaskEntry, _driverScratch, DriverTaskStack, 0u, DriverTaskPriority, _driverScratch + 16, 0u },
                    Done = made => { if (made != 1) _taskCreate = 0; }
                };
            }

            if (!_driverAsleep || _driverWoken) return null;
            _driverWoken = true;
            return new HostCall { Function = _taskNotify, Args = new[] { Read32(_driverScratch + 16), 0u, 0u, 2u, 0u } };   // eIncrement
        }

        /// <summary>A call the idle task made has returned (the core is at <see cref="HostCallReturn"/>, back in the hook's caller's window).</summary>
        private bool FinishHostCall(XtensaCore c)
        {
            if (_idleCall == null || c != _idleCallCore) return false;
            int n = (int)_idleCallInc;
            uint result = c.A(n * 4 + 2);
            var done = _idleCall.Done;
            if (_idleCall.Args.Length > 6) Write32(_idleStack, _idleStackWord);
            _idleCall = null;
            done?.Invoke(result);   // it may queue the next step (allocate, fill, then hand over)
            if (IdleErrand(c) is { } next)
            {
                _idleCall = next;
                StartHostCall(c, next, n, HostCallReturn);   // from the same point
            }
            else
            {
                for (int i = n * 4; i < 16; i++) c.SetA(i, _idleSaved[i - n * 4]);
                c.Ps = (c.Ps & ~0x30000u) | ((uint)n << 16);
                c.Pc = _idleResume;
                _idleCallCore = null;
            }

            return true;
        }

        // ---------------------------------------------------------------- the driver task

        /// <summary>The task begins (it never returns to what called it).</summary>
        private bool ServeDriverTask(XtensaCore c)
        {
            _driverCallInc = (uint)c.CallInc;
            if (_driverCallInc == 0) return false;
            NextDriverCall(c);
            return true;
        }

        private bool FinishDriverCall(XtensaCore c)
        {
            if (_driverCall == null) return false;
            uint result = c.A((int)_driverCallInc * 4 + 2);
            var done = _driverCall.Done;
            _driverCall = null;
            done?.Invoke(result);
            NextDriverCall(c);
            return true;
        }

        private void NextDriverCall(XtensaCore c)
        {
            if (_hostCalls.Count > 0)
            {
                _driverCall = _hostCalls.Dequeue();
            }
            else
            {
                _driverAsleep = true;
                _driverCall = new HostCall { Function = _taskWait, Args = new[] { 0u, 1u, 0xFFFFFFFFu }, Done = _ => _driverAsleep = _driverWoken = false };
            }

            StartHostCall(c, _driverCall, (int)_driverCallInc, DriverTaskReturn);
        }

        /// <summary>
        /// As CALLn would leave it: the return address in a(n*4) with the window increment in its top bits, the arguments in
        /// a(n*4+2)… (the seventh at the caller's stack pointer), CALLINC n for the callee's ENTRY.
        /// </summary>
        private void StartHostCall(XtensaCore c, HostCall call, int n, uint back)
        {
            c.SetA(n * 4, ((uint)n << 30) | (back & 0x3FFFFFFF));
            for (int k = 0; k < Math.Min(6, call.Args.Length) && n * 4 + 2 + k < 16; k++) c.SetA(n * 4 + 2 + k, call.Args[k]);
            if (call.Args.Length > 6) Write32(c.A(1), call.Args[6]);
            c.Ps = (c.Ps & ~0x30000u) | ((uint)n << 16);
            c.Pc = call.Function;
        }
    }
}
