using System.Collections.Generic;
using System.Globalization;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [gecerlilik] Where a run goes past what the models were checked for, said once each, in the app's run log and a headless
    /// run's events alike: a contact held more than a millimetre in, or a joint held a millimetre open, for a fifth of a second.
    /// A blow, or a part placed into another at the start, is pushed out within a few steps; a load the solver cannot carry
    /// stays in (a light body under one more than a hundred times heavier: ModelLimitTests).
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private readonly List<string> _modelLimits = new List<string>();
        private bool _deepContact, _openJoint;
        private double _deepSince = double.NaN, _openSince = double.NaN;
        private const double LimitDepth = 1e-3, LimitHeld = 0.2;

        /// <summary>[gecerlilik] The model limits this run has gone past (English, one line each).</summary>
        public IReadOnlyList<string> ModelLimits => _modelLimits;

        private void CheckModelLimits()
        {
            var scene = Scene;
            double now = scene.Time;
            _deepSince = scene.CurrentPenetration > LimitDepth ? (double.IsNaN(_deepSince) ? now : _deepSince) : double.NaN;
            _openSince = scene.CurrentJointDrift > LimitDepth ? (double.IsNaN(_openSince) ? now : _openSince) : double.NaN;
            if (!_deepContact && !double.IsNaN(_deepSince) && now - _deepSince >= LimitHeld)
            {
                // a light body under a much heavier one: the solver's passes do not carry the load through it
                _deepContact = true;
                string mm = (scene.CurrentPenetration * 1000).ToString("0.0", CultureInfo.InvariantCulture);
                string en = $"A contact stays {mm} mm in ({scene.CurrentPenetrationBodies}): past the rigid contacts' checked range (a light body carrying one more than a hundred times heavier); the positions and the energy books there are not to be trusted";
                _modelLimits.Add(en);
                scene.Report(new PhysicsEvent(now, "geçerlilik", PhysicsEventKind.Information, EventCodes.ModelLimit,
                    $"Bir temas {mm} mm içeride kalıyor ({scene.CurrentPenetrationBodies}): katı temasların sınandığı aralığın dışında (yüz katından ağırını taşıyan hafif bir cisim); oradaki konumlara ve enerji defterine güvenilmez",
                    en, scene.CurrentPenetration, false)
                {
                    Data = new Dictionary<string, double> { ["contact_depth"] = scene.CurrentPenetration, ["limit"] = LimitDepth },
                });
            }

            if (!_openJoint && !double.IsNaN(_openSince) && now - _openSince >= LimitHeld)
            {
                _openJoint = true;
                string mm = (scene.CurrentJointDrift * 1000).ToString("0.0", CultureInfo.InvariantCulture);
                string en = $"Joint {scene.CurrentJointDriftJoint} stays {mm} mm open: past the joints' checked range (a long chain under a heavy load, or too coarse a step); its loads and angles are not to be trusted";
                _modelLimits.Add(en);
                scene.Report(new PhysicsEvent(now, "geçerlilik", PhysicsEventKind.Information, EventCodes.ModelLimit,
                    $"{scene.CurrentJointDriftJoint} eklemi {mm} mm açık kalıyor: eklemlerin sınandığı aralığın dışında (ağır yük altında uzun bir zincir ya da kaba bir adım); yüklerine ve açılarına güvenilmez",
                    en, scene.CurrentJointDrift, false)
                {
                    Data = new Dictionary<string, double> { ["joint_gap"] = scene.CurrentJointDrift, ["limit"] = LimitDepth },
                });
            }
        }
    }
}
