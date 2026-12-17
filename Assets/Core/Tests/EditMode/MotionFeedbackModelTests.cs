using NUnit.Framework;
using UnityEngine;

namespace WheelchairVR.Tests
{
    public sealed class MotionFeedbackModelTests
    {
        private static MotionTelemetry Sample(float speed = 0f, float acceleration = 0f, float yaw = 0f,
            float slope = 0f, float bank = 0f, bool braking = false, bool grounded = true, bool supported = true,
            float lateralAcceleration = 0f)
        {
            Vector3 normal = new Vector3(-Mathf.Tan(bank * Mathf.Deg2Rad), 1f, -Mathf.Tan(slope * Mathf.Deg2Rad));
            return new MotionTelemetry(Vector3.zero, Vector3.forward * speed,
                new Vector3(lateralAcceleration, 0f, acceleration), Quaternion.identity, yaw, grounded,
                normal.normalized, braking, wheelSupportAngles: supported ? new Vector2(slope, bank) : (Vector2?)null);
        }

        private static MotionIntent Run(MotionFeedbackModel model, MotionTelemetry sample, float duration = 1f, float dt = .02f)
        {
            MotionIntent result = default;
            for (int i = 0; i < Mathf.RoundToInt(duration / dt); i++)
                result = model.Step(sample, dt);
            return result;
        }

        [Test]
        public void FlatRoadSettlesToNeutralAtRestAndAtCruisingSpeed()
        {
            var model = new MotionFeedbackModel();
            Assert.That(Run(model, Sample()).Degrees, Is.EqualTo(Vector2.zero));
            Run(model, Sample(speed: 1f, slope: 13f, bank: 5f));
            Assert.That(Run(model, Sample(speed: 1f), 1.5f).Degrees, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void ForwardAndReverseUseSignedAccelerationAndTurning()
        {
            var model = new MotionFeedbackModel();
            MotionTelemetry accelerating = Sample(speed: 1f, acceleration: 2.4f, yaw: .9f, lateralAcceleration: .9f);
            MotionTelemetry reversing = Sample(speed: -1f, acceleration: -2.4f, yaw: .9f, lateralAcceleration: -.9f);
            Vector2 forward = Run(model, accelerating).Degrees;
            Vector2 reverse = Run(new MotionFeedbackModel(), reversing).Degrees;
            Assert.That(forward.x, Is.InRange(1.7f, 1.81f));
            Assert.That(forward.y, Is.GreaterThan(.9f));
            Assert.That(reverse.x, Is.EqualTo(-forward.x).Within(.001f));
            Assert.That(reverse.y, Is.EqualTo(-forward.y).Within(.001f));
            Assert.That(Run(new MotionFeedbackModel(), Sample(speed: 1f, acceleration: -7f, braking: true)).Degrees.x,
                Is.LessThan(-2f));
            Assert.That(Run(new MotionFeedbackModel(), Sample(speed: -1f, acceleration: 7f, braking: true)).Degrees.x,
                Is.GreaterThan(2f));
            Assert.That(Run(new MotionFeedbackModel(), Sample(yaw: 1.2f, braking: true)).Degrees,
                Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void WheelAnglesOverrideTheLegacyNormalAndHoldOnAStationaryGrade()
        {
            var rotation = Quaternion.Euler(0f, 90f, 0f);
            var localNormal = new Vector3(-Mathf.Tan(7f * Mathf.Deg2Rad), 1f, -Mathf.Tan(12f * Mathf.Deg2Rad)).normalized;
            var sample = new MotionTelemetry(Vector3.zero, rotation * Vector3.forward, Vector3.zero,
                rotation, 0f, true, rotation * localNormal, false, wheelSupportAngles: new Vector2(-4f, -3f));
            Vector2 measured = Run(new MotionFeedbackModel(), sample).Degrees;
            Assert.That(sample.LongitudinalSlope, Is.EqualTo(12f).Within(.001f));
            Assert.That(sample.LateralSlope, Is.EqualTo(7f).Within(.001f));
            Assert.That(measured.x, Is.EqualTo(-1.48f).Within(.01f));
            Assert.That(measured.y, Is.EqualTo(-1.38f).Within(.01f));

            var model = new MotionFeedbackModel();
            Assert.That(Run(model, Sample(slope: 14f), 4f).Degrees.x, Is.EqualTo(5f).Within(.01f));
            model.Reset();
            Assert.That(Run(model, Sample(bank: 9f), 9f).Degrees.y, Is.EqualTo(4f).Within(.01f));
        }

        [Test]
        public void UnsupportedWheelsWashOutTerrainWhileValidInertiaContinues()
        {
            var model = new MotionFeedbackModel();
            Run(model, Sample(speed: 1f, slope: 14f));
            MotionTelemetry missing = Sample(speed: 1f, slope: 14f, yaw: 1f, lateralAcceleration: 1f, supported: false);
            float first = model.Step(missing, .02f).Degrees.x;
            Assert.That(first, Is.InRange(3.9f, 4.99f));
            Vector2 settled = Run(model, missing, 1.8f).Degrees;
            Assert.That(settled.x, Is.Zero);
            Assert.That(settled.y, Is.GreaterThan(1f));
            Assert.That(Run(model, default, 1.8f).Degrees, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void CollisionUsesVelocityLossWithoutAddingAnotherDeceleration()
        {
            MotionTelemetry moving = Sample(speed: 1.4f);
            var model = new MotionFeedbackModel();
            model.ApplyImpact(moving, 1f);
            Assert.That(Run(model, moving, .12f).Degrees.x, Is.LessThan(-.25f));
            Assert.That(Run(model, moving, 2.5f).Degrees.x, Is.Zero);

            var withCollision = new MotionFeedbackModel();
            withCollision.ApplyImpact(moving, 1f);
            MotionTelemetry braking = Sample(speed: 1.4f, acceleration: -7f, braking: true);
            Assert.That(Run(withCollision, braking, .14f).Pitch,
                Is.EqualTo(Run(new MotionFeedbackModel(), braking, .14f).Pitch).Within(.001f));
            withCollision.Reset();
            Assert.That(withCollision.Step(moving, .02f).Degrees, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void DiagonalTerrainAndInertiaFitTheCombinedEnvelope()
        {
            MotionTelemetry sample = Sample(speed: 2f, acceleration: 3f, yaw: 1f, slope: 14f, bank: 9f, lateralAcceleration: 2f);
            MotionIntent command = Run(new MotionFeedbackModel(), sample);
            Assert.That(new Vector2(command.Pitch, command.Roll).magnitude, Is.EqualTo(1f).Within(.001f));
            Assert.That(command.Degrees.x, Is.GreaterThan(2f));
            Assert.That(command.Degrees.y, Is.GreaterThan(2f));
        }

        [Test]
        public void TimeConstantsUseSecondsAndInvalidSamplesSettle()
        {
            MotionTelemetry sample = Sample(speed: 1f, acceleration: 2f, slope: 8f, bank: 5f);
            var model = new MotionFeedbackModel();
            MotionIntent fine = Run(model, sample, .4f, .01f);
            MotionIntent coarse = Run(new MotionFeedbackModel(), sample, .4f, .04f);
            Assert.That(fine.Pitch, Is.EqualTo(coarse.Pitch).Within(.001f));
            Assert.That(model.Step(sample, float.NaN).Pitch, Is.EqualTo(fine.Pitch));
            Assert.That(model.Step(sample, float.PositiveInfinity).Roll, Is.EqualTo(fine.Roll));
            Assert.That(Run(model, default, 2f).Degrees, Is.EqualTo(Vector2.zero));
            Assert.That(new MotionIntent(float.NaN, float.NegativeInfinity).Degrees, Is.EqualTo(Vector2.zero));
        }

        [TestCase(2f, 3f)]
        [TestCase(5f, 4f)]
        public void CommandLimiterTracksAxisReversalAndNeutral(float pitch, float roll)
        {
            var limits = new Vector2(pitch, roll);
            Vector2 angles = Vector2.zero;
            Vector2 speed = Vector2.zero;
            for (int i = 0; i < 215; i++)
            {
                float target = i < 50 ? 2f * pitch : i < 100 ? -2f * pitch : 0f;
                CheckStep(ref angles, ref speed, new Vector2(target, 0f), limits);
                if (i == 49)
                    Assert.That(angles.x, Is.EqualTo(pitch).Within(.002f));
                if (i == 99)
                    Assert.That(angles.x, Is.EqualTo(-pitch).Within(.01f));
            }

            Assert.That(angles, Is.EqualTo(Vector2.zero));
            Assert.That(speed, Is.EqualTo(Vector2.zero));
        }

        [TestCase(2f, 3f)]
        [TestCase(5f, 4f)]
        public void JointCommandFollowsRotatingAndReversingTargetsInsideEllipse(float pitch, float roll)
        {
            var limits = new Vector2(pitch, roll);
            Vector2 angles = new Vector2(pitch, 0f);
            Vector2 speed = Vector2.zero;
            var across = new Vector2(-.2f * pitch, 1.4f * roll);
            for (int i = 0; i < 85; i++)
                CheckStep(ref angles, ref speed, across, limits);
            Assert.That(angles.y, Is.GreaterThan(.96f * roll));

            for (int i = 0; i < 2600; i++)
            {
                float heading = i * .041f + (i / 80 % 2 == 0 ? 0f : Mathf.PI);
                var target = new Vector2(pitch * Mathf.Cos(heading), roll * Mathf.Sin(heading));
                float dt = i % 4 == 0 ? .013f : i % 4 == 1 ? .037f : .05f;
                CheckStep(ref angles, ref speed, target, limits, dt);
            }

            for (int i = 0; i < 48; i++)
                CheckStep(ref angles, ref speed, Vector2.zero, limits);
            Assert.That(angles, Is.EqualTo(Vector2.zero));
            Assert.That(speed, Is.EqualTo(Vector2.zero));
        }

        [TestCase(2f, 3f)]
        [TestCase(5f, 4f)]
        public void NearBoundaryAtFullSpeedTheCommandCanReverseOrReturnToNeutral(float pitch, float roll)
        {
            var limits = new Vector2(pitch, roll);
            Vector2[] speeds = { new Vector2(6f, 0f), new Vector2(-6f, 0f), new Vector2(6f, 6f), new Vector2(0f, 6f) };
            float tangentPitch = pitch * Mathf.Sqrt(1f - .501f * .501f / (roll * roll)) * .99994f;
            Vector2[] starts =
            {
                new Vector2(pitch - 1f, 0f),
                new Vector2(pitch, 0f),
                new Vector2(.5999f * pitch - 1f, .7999f * roll - 1f),
                new Vector2(tangentPitch, -.5f)
            };

            for (int start = 0; start < starts.Length; start++)
            {
                foreach (Vector2 initialTarget in new[] { Vector2.zero, new Vector2(-pitch, -roll) })
                {
                    Vector2 angles = starts[start];
                    Vector2 speed = speeds[start];
                    for (int i = 0; i < 66; i++)
                        CheckStep(ref angles, ref speed, i < 18 ? initialTarget : Vector2.zero, limits);
                    Assert.That(angles, Is.EqualTo(Vector2.zero), $"initial state {start}");
                    Assert.That(speed, Is.EqualTo(Vector2.zero), $"initial state {start}");
                }
            }
        }

        [Test]
        public void DisabledAxisAndNonFiniteTargetsKeepValidCommands()
        {
            var limits = new Vector2(0f, 3f);
            Vector2 angles = Vector2.zero;
            Vector2 speed = Vector2.zero;
            for (int i = 0; i < 45; i++)
                CheckStep(ref angles, ref speed, new Vector2(7f, 3f), limits);
            Assert.That(angles.y, Is.EqualTo(3f).Within(.002f));
            for (int i = 0; i < 45; i++)
                CheckStep(ref angles, ref speed, new Vector2(float.NaN, float.PositiveInfinity), limits);
            Assert.That(angles, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void LaboratoryCalibrationRestoresLongitudinalCuesWithoutIncreasingGrade()
        {
            var limits = new Vector2(2f, 3f);
            MotionIntent inertial = Run(new MotionFeedbackModel(), Sample(speed: 1f, acceleration: 1.5f));
            MotionIntent brake = Run(new MotionFeedbackModel(), Sample(speed: 1f, acceleration: -5f, braking: true));
            Vector2 launchTarget = MotionCommandLimiter.LaboratoryTarget(inertial, limits, 1f);
            Vector2 brakeTarget = MotionCommandLimiter.LaboratoryTarget(brake, limits, 1f);
            Assert.That(launchTarget.x, Is.EqualTo(inertial.Degrees.x * .8f).Within(.001f));
            Assert.That(brakeTarget.x, Is.EqualTo(brake.Degrees.x * .8f).Within(.001f));
            Assert.That(brakeTarget.x, Is.LessThan(-1.85f));

            MotionIntent slope = Run(new MotionFeedbackModel(), Sample(slope: 14f, bank: 6f));
            Vector2 grade = MotionCommandLimiter.LaboratoryTarget(slope, limits, 1f);
            Assert.That(grade.x, Is.EqualTo(2f * slope.Pitch).Within(.001f));
            Assert.That(grade.y, Is.EqualTo(3f * slope.Roll).Within(.001f));
            Assert.That(MotionCommandLimiter.LaboratoryTarget(brake, limits, 0f), Is.EqualTo(Vector2.zero));
        }

        private static void CheckStep(ref Vector2 angles, ref Vector2 speed, Vector2 target, Vector2 limits,
            float dt = MotionCommandLimiter.Interval)
        {
            Vector2 previous = angles;
            Vector2 previousSpeed = speed;
            angles = MotionCommandLimiter.Step(angles, target, limits, ref speed, dt);
            Vector2 actualSpeed = (angles - previous) / dt;
            Assert.That(Mathf.Abs(actualSpeed.x), Is.LessThanOrEqualTo(MotionCommandLimiter.Rate + .00008f));
            Assert.That(Mathf.Abs(actualSpeed.y), Is.LessThanOrEqualTo(MotionCommandLimiter.Rate + .00008f));
            Assert.That(Mathf.Abs(actualSpeed.x - previousSpeed.x) / dt,
                Is.LessThanOrEqualTo(MotionCommandLimiter.Acceleration + .006f));
            Assert.That(Mathf.Abs(actualSpeed.y - previousSpeed.y) / dt,
                Is.LessThanOrEqualTo(MotionCommandLimiter.Acceleration + .006f));
            AssertInsideEllipse(angles, limits);
            float stoppingTimeFactor = Mathf.Max(Mathf.Abs(speed.x), Mathf.Abs(speed.y)) /
                (2f * MotionCommandLimiter.Acceleration);
            AssertInsideEllipse(angles + speed * stoppingTimeFactor, limits);
        }

        private static void AssertInsideEllipse(Vector2 angles, Vector2 limits)
        {
            if (limits.x == 0f)
                Assert.That(angles.x, Is.Zero);
            float x = limits.x > 0f ? angles.x / limits.x : 0f;
            float y = angles.y / limits.y;
            Assert.That(x * x + y * y, Is.LessThanOrEqualTo(1.000001f));
        }
    }
}
