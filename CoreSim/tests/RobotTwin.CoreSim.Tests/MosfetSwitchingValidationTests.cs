using System;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [validation] A MOSFET switched on into a clamped constant current: the gate-charge test circuit of the datasheets.
    /// With the transistor's capacitances constant the turn-on has closed-form phases: the gate charges through R_g with
    /// τ = R_g (C_gs + C_gd) to the threshold (delay) and on to the plateau voltage V_p = V_th + √(2 I / K) while the
    /// current moves from the clamp diode to the transistor; then on the Miller plateau the whole gate current
    /// (V_drive − V_p) / R_g discharges C_gd while the drain falls from the clamp to V_p − V_th; the gate charge to the
    /// drive voltage is C_gs V_drive + C_gd (V_drive + V_clamp − V_ds,on) whatever the path. IRFZ44N-like values.
    /// </summary>
    [Trait("Category", "Analog")]
    public class MosfetSwitchingValidationTests
    {
        private readonly ITestOutputHelper _out;

        public MosfetSwitchingValidationTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void TheTurnOnFollowsTheGateChargeModel()
        {
            // the gate pulse comes once the switch-on of the supply (its dv/dt through C_gd) has died away: 20 τ
            const double Vdd = 24, Vdrive = 10, Rg = 10, I0 = 10, Cgs = 1.3e-9, Cgd = 0.2e-9, Vth = 3, delay = 300e-9;
            var c = new AnalogCircuit();
            int vdd = c.Node("vdd"), drv = c.Node("drv"), gate = c.Node("gate"), sw = c.Node("sw");
            c.Add(new VoltageSource("VDD", vdd, 0, Vdd));
            c.Add(new VoltageSource("VG", drv, 0, new PulseWaveform(0, Vdrive, 1e-3, 5e-4, delay, 1e-12, 1e-12)));
            c.Add(new Resistor("RG", drv, gate, Rg));
            c.Add(new CurrentSource("I0", sw, 0, I0));   // pushes 10 A into the switch node
            c.Add(new Diode("D1", sw, vdd));               // the clamp: the current goes to the supply while the switch is off
            var q = c.Add(new Mosfet("Q1", sw, gate, 0) { Threshold = Vth, ChannelModulation = 0, GateSourceCapacitance = Cgs, GateDrainCapacitance = Cgd });
            q.SetOnResistance(0.0175, 10);
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 5e-11 });
            sim.Initialize();
            while (sim.Time < delay - 1e-12) sim.Step(Math.Min(5e-11, delay - sim.Time));
            double vClamp = sim.NodeVoltage("sw");
            Assert.InRange(sim.NodeVoltage("gate"), -0.01, 0.01);   // settled: the gate back at 0 V

            double K = q.Transconductance, tau = Rg * (Cgs + Cgd), vp = Vth + Math.Sqrt(2 * I0 / K), vov = vp - Vth;
            double tTh = tau * Math.Log(Vdrive / (Vdrive - Vth)), tP = tau * Math.Log(Vdrive / (Vdrive - vp));
            double tPlateau = Cgd * (vClamp - vov) * Rg / (Vdrive - vp);
            double vdsOn = I0 / (K * (Vdrive - Vth));

            double prevT = sim.Time, prevVg = sim.NodeVoltage("gate"), prevVd = vClamp, qg = 0;
            double atTh = double.NaN, fallStart = double.NaN, fallEnd = double.NaN;
            double Cross(double t0, double a, double t1, double b, double level) => t0 + (level - a) / (b - a) * (t1 - t0);
            while (sim.Time < delay + 300e-9)
            {
                sim.Step(5e-11);
                double t = sim.Time, vg = sim.NodeVoltage("gate"), vd = sim.NodeVoltage("sw");
                qg += 0.5 * ((Vdrive - prevVg) + (Vdrive - vg)) / Rg * (t - prevT);
                if (double.IsNaN(atTh) && vg >= Vth) atTh = Cross(prevT, prevVg, t, vg, Vth);
                if (double.IsNaN(fallStart) && vd <= vClamp - 0.2) fallStart = Cross(prevT, prevVd, t, vd, vClamp - 0.2);
                if (double.IsNaN(fallEnd) && vd <= vov) fallEnd = Cross(prevT, prevVd, t, vd, vov);
                (prevT, prevVg, prevVd) = (t, vg, vd);
            }

            double qgTheory = Cgs * Vdrive + Cgd * (Vdrive + vClamp - sim.NodeVoltage("sw"));
            double plateau = fallEnd - fallStart;
            _out.WriteLine($"clamp {vClamp:0.000} V, K {K:0.00} A/V², V_p {vp:0.000} V, τ {tau * 1e9:0.00} ns");
            _out.WriteLine($"to V_th: {(atTh - delay) * 1e9:0.000} ns (theory {tTh * 1e9:0.000} ns, {((atTh - delay) / tTh - 1) * 100:0.0} %)");
            _out.WriteLine($"drain starts to fall at {(fallStart - delay) * 1e9:0.000} ns (V_p reached in theory at {tP * 1e9:0.000} ns); Miller plateau {plateau * 1e9:0.000} ns (theory {tPlateau * 1e9:0.000} ns, {(plateau / tPlateau - 1) * 100:0.0} %)");
            _out.WriteLine($"gate charge {qg * 1e9:0.000} nC (C·V {qgTheory * 1e9:0.000} nC, {(qg / qgTheory - 1) * 100:0.00} %); V_ds,on {sim.NodeVoltage("sw") * 1e3:0.0} mV (≈ I/(K·V_ov) {vdsOn * 1e3:0.0} mV)");
            ValidationRecord.Row("el.mosfet-vth", tTh * 1e9, (atTh - delay) * 1e9, "ns", 3, 1);   // [d21-1b]
            ValidationRecord.Row("el.mosfet-plateau", tPlateau * 1e9, plateau * 1e9, "ns", 3, 1);
            ValidationRecord.Row("el.mosfet-charge", qgTheory * 1e9, qg * 1e9, "nC", 3, 1);
            Assert.InRange((atTh - delay) / tTh, 0.97, 1.03);
            Assert.InRange((fallStart - delay) / tP, 0.95, 1.08);
            Assert.InRange(plateau / tPlateau, 0.93, 1.07);
            Assert.InRange(qg / qgTheory, 0.98, 1.02);
            Assert.InRange(sim.NodeVoltage("sw") / vdsOn, 0.9, 1.15);
        }

        /// <summary>
        /// [anahtarlama-kaybi] The energy a switching transition loses, as a double-pulse test measures it, against the
        /// gate-charge model's closed form. Turn-on: while the gate climbs from V_th to the plateau the current moves into the
        /// channel with the drain at the clamp (V_clamp·∫½K(v_g − V_th)² dt, v_g = V_d(1 − e^(−t/τ))); on the plateau the drain
        /// falls linearly carrying I plus the gate current C_gd passes ((V_clamp + V_ov)/2·(I + I_g)·t_p). Turn-off mirrors it:
        /// the drain rises on the plateau carrying I − I_g, V_p = V_th + √(2(I − I_g)/K), then the current falls with the gate.
        /// A drain-source capacitance adds ½·C_ds·V² at turn-on (emptied through the channel) and takes some of the current at
        /// turn-off. The loss heats the junction: it is in <see cref="Mosfet.Power"/>, so the thermal state sees it.
        /// </summary>
        [Fact]
        public void TheSwitchingEnergyFollowsTheGateChargeModel()
        {
            const double Vdd = 24, Vdrive = 10, Rg = 10, I0 = 10, Cgs = 1.3e-9, Cgd = 0.2e-9, Vth = 3, delay = 300e-9, width = 400e-9;
            (double On, double Off, Mosfet Q, double Clamp) Run(double cds)
            {
                var c = new AnalogCircuit();
                int vdd = c.Node("vdd"), drv = c.Node("drv"), gate = c.Node("gate"), sw = c.Node("sw");
                c.Add(new VoltageSource("VDD", vdd, 0, Vdd));
                c.Add(new VoltageSource("VG", drv, 0, new PulseWaveform(0, Vdrive, 1e-3, width, delay, 1e-12, 1e-12)));
                c.Add(new Resistor("RG", drv, gate, Rg));
                c.Add(new CurrentSource("I0", sw, 0, I0));
                c.Add(new Diode("D1", sw, vdd));
                var q = c.Add(new Mosfet("Q1", sw, gate, 0) { Threshold = Vth, ChannelModulation = 0, GateSourceCapacitance = Cgs, GateDrainCapacitance = Cgd, DrainSourceCapacitance = cds });
                q.SetOnResistance(0.0175, 10);
                var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 5e-11 });
                sim.Initialize();
                while (sim.Time < delay - 1e-12) sim.Step(Math.Min(5e-11, delay - sim.Time));
                double clamp = sim.NodeVoltage("sw");
                int before = q.Transitions;   // the supply's switch-on lifts the gate through C_gd: a transition of nanojoules
                while (sim.Time < delay + width - 1e-12) sim.Step(Math.Min(5e-11, delay + width - sim.Time));
                Assert.Equal(before + 1, q.Transitions);
                double on = q.LastSwitchingEnergy;
                while (sim.Time < delay + width + 300e-9) sim.Step(5e-11);
                Assert.Equal(before + 2, q.Transitions);
                return (on, q.LastSwitchingEnergy, q, clamp);
            }

            var (on, off, m, vClamp) = Run(0);
            double K = m.Transconductance, tau = Rg * (Cgs + Cgd);
            double Current(double vg) => vg > Vth ? 0.5 * K * (vg - Vth) * (vg - Vth) : 0;
            double Integral(Func<double, double> vg, double t0, double t1)
            {
                int n = 4000;
                double h = (t1 - t0) / n, sum = 0;
                for (int k = 0; k < n; k++) sum += Current(vg(t0 + (k + 0.5) * h)) * h;
                return sum;
            }

            // On the plateau the drain moves at I_g / C_gd, so C_ds passes I_g·C_ds/C_gd: the channel carries I + I_g(1 + C_ds/C_gd)
            // at turn-on (C_ds emptying through it: ½·C_ds·(V² − V_ov²) more) and I − I_g(1 + C_ds/C_gd) at turn-off.
            (double On, double Off, double PlateauOn, double PlateauOff, double Rise, double Fall) Theory(double cds)
            {
                double share = 1 + cds / Cgd, vpOn = Vth + Math.Sqrt(2 * I0 / K);
                for (int k = 0; k < 30; k++) vpOn = Vth + Math.Sqrt(2 * (I0 + (Vdrive - vpOn) / Rg * share) / K);
                double vovOn = vpOn - Vth, igOn = (Vdrive - vpOn) / Rg;
                double tTh = tau * Math.Log(Vdrive / (Vdrive - Vth)), tP = tau * Math.Log(Vdrive / (Vdrive - Vth - Math.Sqrt(2 * I0 / K)));
                double rise = vClamp * Integral(t => Vdrive * (1 - Math.Exp(-t / tau)), tTh, tP);
                double tOn = Cgd * (vClamp - vovOn) * Rg / (Vdrive - vpOn);
                double on = rise + 0.5 * (vClamp + vovOn) * (I0 + igOn) * tOn + 0.5 * cds * (vClamp * vClamp - vovOn * vovOn);
                double vpOff = vpOn;
                for (int k = 0; k < 30; k++) vpOff = Vth + Math.Sqrt(2 * Math.Max(0, I0 - vpOff / Rg * share) / K);
                double vovOff = vpOff - Vth, igOff = vpOff / Rg;
                double tOff = Cgd * (vClamp - vovOff) * Rg / vpOff;
                double fall = vClamp * Integral(t => vpOff * Math.Exp(-t / tau), 0, tau * Math.Log(vpOff / Vth));
                double off = 0.5 * (vClamp + vovOff) * (I0 - igOff * share) * tOff + fall;
                return (on, off, tOn, tOff, rise, fall);
            }

            var (onTheory, offTheory, tPlateauOn, tPlateauOff, rise, fall) = Theory(0);
            _out.WriteLine($"turn-on {on * 1e6:0.000} µJ (theory {onTheory * 1e6:0.000} µJ: rise {rise * 1e6:0.000}, plateau {tPlateauOn * 1e9:0.00} ns), {(on / onTheory - 1) * 100:0.0} %");
            _out.WriteLine($"turn-off {off * 1e6:0.000} µJ (theory {offTheory * 1e6:0.000} µJ: plateau {tPlateauOff * 1e9:0.00} ns, fall {fall * 1e6:0.000}), {(off / offTheory - 1) * 100:0.0} %");
            ValidationRecord.Row("el.mosfet-eon", onTheory * 1e6, on * 1e6, "µJ", 3, 1);
            ValidationRecord.Row("el.mosfet-eoff", offTheory * 1e6, off * 1e6, "µJ", 3, 1);
            Assert.InRange(on / onTheory, 0.93, 1.07);
            Assert.InRange(off / offTheory, 0.93, 1.07);

            // with the output capacitance: ½·C_ds·V² more at turn-on, less at turn-off (the capacitance takes some of the current)
            const double Cds = 0.5e-9;
            var (onC, offC, _, _) = Run(Cds);
            var withCds = Theory(Cds);
            _out.WriteLine($"with C_ds {Cds * 1e9:0.0} nF: turn-on {onC * 1e6:0.000} µJ (theory {withCds.On * 1e6:0.000}, {(onC / withCds.On - 1) * 100:0.0} %), turn-off {offC * 1e6:0.000} µJ (theory {withCds.Off * 1e6:0.000}, {(offC / withCds.Off - 1) * 100:0.0} %)");
            Assert.InRange(onC / withCds.On, 0.93, 1.07);
            Assert.InRange(offC / withCds.Off, 0.9, 1.1);
        }
    }
}
