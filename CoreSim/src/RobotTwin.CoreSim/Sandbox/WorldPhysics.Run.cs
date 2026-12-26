using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analog;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [hf-derleyici] The world's step run from its compiled plan: each operator's work (run when it has something to apply
    /// to, true when it ran) and what follows it whether it ran or not (its stage's forces taken under their name, the
    /// solvers' timers). The order is the plan's (PhysicsPlan.Compile), today the step's own as it was written in Advance.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>The plan's order, compiled once from the catalogue.</summary>
        private static readonly PhysicsOperator[] PlanOrder = System.Linq.Enumerable.ToArray(PhysicsPlan.Compile().Order);

        private readonly (Func<bool> Run, Action? After)[] _entries = new (Func<bool>, Action?)[PhysicsOperator.All.Count];
        private AnalogSimulator? _stepSim;

        /// <summary>
        /// [hf-derleyici] Whether an operator that writes or adds to the bodies' pose, velocity or forces has run since the
        /// ledger last took the forces: a take after none would book nothing, so it is left out (the ledger's look at every
        /// body's energy was the step's largest cost after the bodies' own in a plain world).
        /// </summary>
        private bool _movedSinceTake = true;
        private long _lapStamp;

        /// <summary>What the bodies' operator does once their step is done (apart from it, so the step alone can run beside the circuit).</summary>
        private void AfterBodies()
        {
            WeighVessels();   // [roket-adim] Sandbox/WorldPhysics.Gas.cs
            InduceCoils(Step);   // [enerji-induksiyon] what the coming step of the circuit has induced in it (Sandbox/WorldPhysics.Induction.cs)
            if (_fastened.Count > 0) StepGlue(Step);   // [yapisma] Sandbox/WorldPhysics.Bonds.cs
            StepFracture();   // [canli-kirilma] Sandbox/WorldPhysics.Fracture.cs
            if (_stepSim != null && _brokenBoards.Count > 0) OpenBoards(_stepSim);   // [kirilma-kart] Sandbox/WorldPhysics.Boards.cs
            KeepRestingContacts();   // [hf-cizge] a body falling asleep keeps its contacts in the graph (Sandbox/WorldPhysics.Graph.cs)
        }

        private void Lap(ref double seconds, ref long bytes) => _lapStamp = Lap(ref seconds, ref bytes, _lapStamp);

        /// <summary>Each operator's work and what follows it, once the world is built.</summary>
        private void BuildEntries()
        {
            void On(PhysicsOperator op, Action work, Action? after = null) => _entries[op.Index] = (() => { work(); return true; }, after);
            void When(PhysicsOperator op, Func<bool> work, Action? after = null) => _entries[op.Index] = (work, after);

            On(PhysicsOperator.Guard, GuardState);   // [dr-gecersiz-durum] what the last step left: kept as the good state, or the run stops (Sandbox/WorldPhysics.Guard.cs)
            On(PhysicsOperator.Fast, ApplyFast);   // [h13] the fast mode's solver, or back to the accurate one
            On(PhysicsOperator.ModelLimits, CheckModelLimits);   // [gecerlilik] where the last step left the contacts and joints (Sandbox/WorldPhysics.Limits.cs)
            On(PhysicsOperator.Validity, CheckValidity);   // [gecerlilik-uyari] each model's own range (Sandbox/WorldPhysics.Validity.cs)
            On(PhysicsOperator.PreviousPose, () =>
            {
                foreach (var it in _items.Values)
                {
                    // [interpolate] where each body stood before this step
                    it.PrevPosition = it.Body.Position;
                    it.PrevOrientation = it.Body.Orientation;
                    it.HasPrev = true;
                }
            });
            // [enerji-momentum] the books open on what the bodies and the liquids hold before anything of the first step
            // (opened after the liquids had stepped, their first push on a jolted box was in neither's books)
            On(PhysicsOperator.MomentumBooks, StartMomentum);
            On(PhysicsOperator.Sources, () =>
            {
                _lapStamp = System.Diagnostics.Stopwatch.GetTimestamp();
                _lapBytes = GC.GetAllocatedBytesForCurrentThread();   // [d13-1]
                BookSources(Step);   // [cf-enerji-defteri] the cells' and supplies' energy into the circuit over the step
            },
            // [cf-enerji-defteri] each stage's forces on the bodies under its name (Sandbox/WorldPhysics.Energy.cs); what is on
            // them now came between two steps: a script's or the API's push
            () => TakeForces("adımlar arası itiş", EnergyAccount.Room));
            On(PhysicsOperator.Switches, StepSwitches);   // [launch] timed and clicked switches (Sandbox/WorldPhysics.Launch.cs)
            On(PhysicsOperator.JointDrives, DriveJoints);   // [drive] motors on hinges and sliders (imported robots' axes)
            On(PhysicsOperator.Actuators, () => DriveActuators(_stepSim));
            On(PhysicsOperator.ReadyParts, DriveReady);   // [objs] propellers at their hubs' speed
            On(PhysicsOperator.Fans, DriveFans, () => TakeForces("pervane", EnergyAccount.Room));   // [cf-aktuator] cased fans' discs at their rotors' speed
            On(PhysicsOperator.Machines, () => StepMachines(_stepSim), () =>   // [arm]
            {
                TakeForces("makineler", EnergyAccount.Fluid);
                Lap(ref Times.Drives, ref Times.DrivesBytes);
            });
            When(PhysicsOperator.ScriptsBefore, () =>
            {
                if (Sdk == null) return false;
                Sdk.BeforeStep(Step, _stepSim);   // [sdk]
                return true;
            }, () =>
            {
                TakeForces("ortam", EnergyAccount.Room);   // the room's wind, buoyancy and spin drag, fields, behaviours
                Lap(ref Times.Scripts, ref Times.ScriptsBytes);
            });
            On(PhysicsOperator.Launches, ReleaseLaunches, () => TakeForces("fırlatma", EnergyAccount.Room));   // [uav] hand launch after a hold
            On(PhysicsOperator.Wings, () => StepWings(Step), () => TakeForces("kanatlar", EnergyAccount.Room));   // [aero] wings, tails, fins (Sandbox/WorldPhysics.Wings.cs)
            On(PhysicsOperator.Air3D, StepAir3D, () => TakeForces("3B hava", EnergyAccount.Room));   // [d3-8] the 3D air around the parts that fly in it
            On(PhysicsOperator.Gas, () => StepGas(Step, _stepSim), () => TakeForces("gaz", EnergyAccount.Fluid));   // [gas] vessels: burn, flow, thrust (Sandbox/WorldPhysics.Gas.cs)
            On(PhysicsOperator.Lids, () => PressLids(Step), () => TakeForces("buhar basıncı", EnergyAccount.Vapour));   // [e-buhar-basinc] a closed vessel's gas on its lid
            On(PhysicsOperator.Chutes, StepChutes, () => TakeForces("paraşüt", EnergyAccount.Room));   // [launch] recovery parachutes
            On(PhysicsOperator.ConstantForces, StepConstantForces, () => TakeForces("sabit kuvvet", EnergyAccount.Room));   // [cforce] constant pushes and twists
            On(PhysicsOperator.TimedLoads, StepTimedLoads, () => TakeForces(TimedLoadSite, EnergyAccount.Room));   // [yuk-cizelgesi] Sandbox/WorldPhysics.TimedLoads.cs
            On(PhysicsOperator.Magnets, () => StepMagnets(false));   // [cf-manyetik] the magnets pull the steel in front of their faces (their field's energy)
            On(PhysicsOperator.MagnetPairs, StepMagnetPairs, () => TakeForces("mıknatıs", EnergyAccount.Elastic));   // [dr-miknatis-kutup] and push and pull each other by their poles
            On(PhysicsOperator.Coils, () => StepMagnets(true), () => TakeForces("bobin", EnergyAccount.Electrical));   // [cf-manyetik] the coils pull with their current (the circuit's energy)
            On(PhysicsOperator.Induction, () => StepInduction(Step), () =>   // [em-induksiyon] induced voltages in the coils, the coils' and the eddy rings' push on the magnets
            {
                TakeForces("indüksiyon", EnergyAccount.Electrical);
                Lap(ref Times.Air, ref Times.AirBytes);
            });
            On(PhysicsOperator.FlexSubstep, () => FlexSubstep(), () =>   // [shared] the flexible bodies' substep: finer while they touch something
            {
                TakeForces("esnek gövdeler", EnergyAccount.Elastic);
                Lap(ref Times.Flex, ref Times.FlexBytes);
            });
            On(PhysicsOperator.Valves, StepValves);   // [cf-aktuator] the solenoid valves' coils pull in or let go
            On(PhysicsOperator.Pumps, () => StepPumps(Step));   // [cf-aktuator] the pumps lift their liquid to their hoses' ends
            On(PhysicsOperator.Liquids, () => StepLiquids(Step));   // [liquid] before the bodies, against where they are going: its push acts in this step
            On(PhysicsOperator.Soak, () => SoakLiquids(Step));   // [e-toprak] liquid lying on loose ground soaks into it (Sandbox/WorldPhysics.Soil.cs)
            On(PhysicsOperator.LiquidSections, () => MeasureLiquidSections());   // [sivi-olcum] the liquid crossing the measuring sections
            On(PhysicsOperator.Waters, () => StepWaters(Step), () =>   // [f-acik-su] open water's buoyancy, drag and waves, in this step too
            {
                TakeForces("sıvı itişi", EnergyAccount.Fluid);
                Lap(ref Times.Liquids, ref Times.LiquidsBytes);
            });
            On(PhysicsOperator.Bodies, () =>
            {
                Scene.Step(Step);
                AfterBodies();
            });
            When(PhysicsOperator.Impacts, () =>   // [r-cesit-2] a render's impacts between its samples (Sandbox/WorldPhysics.Impacts.cs)
            {
                if (!KeepImpacts) return false;
                KeepImpactPeaks();
                return true;
            });
            On(PhysicsOperator.PushBooks, () =>
            {
                BookTimedLoads();   // [yuk-cizelgesi] a held speed's force, read after the step
                BookPushes();   // [cf-enerji-defteri] what those forces, the air and the drives did on the bodies over the step
                MarkForces();
            }, () => Lap(ref Times.Bodies, ref Times.BodiesBytes));
            On(PhysicsOperator.Flex, StepFlex);   // [flex] stresses, yield, plastic hinges (Sandbox/WorldPhysics.FlexState.cs)
            On(PhysicsOperator.Hinges, StepHinges);   // [canli-mentese] living hinges' bending, set and fatigue (Sandbox/WorldPhysics.LivingHinge.cs)
            On(PhysicsOperator.Life, () => StepLife(Step), () =>   // [rulman-asinma] rolling bearings' L10 used (Sandbox/WorldPhysics.Life.cs)
            {
                TakeForces("esnek gövdeler", EnergyAccount.Elastic);
                Lap(ref Times.Flex, ref Times.FlexBytes);
            });
            On(PhysicsOperator.Triggers, StepTriggers);   // [trigger] who is inside each zone now
            On(PhysicsOperator.Resonance, StepResonance, () => Lap(ref Times.Bodies, ref Times.BodiesBytes));   // [rezonans-uyari] motors and propellers near a natural frequency
            // [phys] The ropes after the bodies: their contacts are solved against where the parts are now (stepped first, a
            // wire inside a plane at 12 m/s trailed its fuselage by 12 mm), and their pull on the plugs is applied in the next step.
            On(PhysicsOperator.Field, StepField, () => TakeForces("manyetik alan", EnergyAccount.Electrical));   // [em-alan] the field's push on the currents in the cables, and back on the magnets
            On(PhysicsOperator.Cables, () => StepCables(Step), () => TakeForces("kablo çekişi", EnergyAccount.Elastic));   // applied in the next step
            On(PhysicsOperator.Cloths, () => StepCloths(Step), () =>   // [kumas-zar] the cloths after the bodies, as the ropes: their push acts in the next step
            {
                TakeForces("kumaş", EnergyAccount.Elastic);
                Lap(ref Times.Cables, ref Times.CablesBytes);
                Lap(ref Times.Liquids, ref Times.LiquidsBytes);
            });
            On(PhysicsOperator.FeedBack, () =>
            {
                FeedBack();
            }, () => Lap(ref Times.Drives, ref Times.DrivesBytes));
            When(PhysicsOperator.ScriptsAfter, () =>
            {
                if (Sdk == null) return false;
                Sdk.AfterStep(Step, _stepSim);   // [sdk]
                return true;
            }, () =>
            {
                TakeForces("betik", EnergyAccount.Room);
                Lap(ref Times.Scripts, ref Times.ScriptsBytes);
            });
            On(PhysicsOperator.Thermal, () => StepThermal(Step, _stepSim));   // [thermal]
            On(PhysicsOperator.Interactions, () => UpdateInteractions(), () => Lap(ref Times.Thermal, ref Times.ThermalBytes));   // [hf-cizge] the graph's edges made and gone in this step
            When(PhysicsOperator.Links, () =>
            {
                // [hf-denetim] checked when the world's interactions changed (at most every half second), else every
                // LinkCheckSteps: checked every half second, the model's own answer (3–6 ms) took 19–33 % of a step in the
                // worlds it covers, asked the same question while nothing was made or gone
                if (LinkModel == null) return false;
                long since = ++_linkTick - _linkCheckedAt;
                bool changed = InteractionChangeCount != _linkChangesSeen;
                if (!(changed && since >= 500) && since < LinkCheckSteps) return false;
                _linkCheckedAt = _linkTick;
                _linkChangesSeen = InteractionChangeCount;
                CheckLinks();
                return true;
            });
            When(PhysicsOperator.Ranging, () =>
            {
                if (++_sonarTick % 5 != 0) return false;
                Ranging();
                return true;
            }, () => Lap(ref Times.Sensors, ref Times.SensorsBytes));

            foreach (var op in PhysicsOperator.All)
                if (_entries[op.Index].Run == null) throw new InvalidOperationException("no work for the operator " + op.Id);
        }
    }
}
