using NUnit.Framework;
using UnityEngine;

namespace WheelchairVR.Tests
{
    public sealed class WheelchairCommandTests
    {
        [Test]
        public void DefaultCommandIsNeutral()
        {
            WheelchairCommand command = default;
            Assert.That(command.Throttle, Is.Zero);
            Assert.That(command.Steering, Is.Zero);
            Assert.That(command.Brake, Is.False);
        }

        [Test]
        public void InputAxesAreClampedAndNonFiniteValuesGoNeutral()
        {
            var clamped = new WheelchairCommand(-3f, 2f, true);
            Assert.That(clamped.Throttle, Is.EqualTo(-1f));
            Assert.That(clamped.Steering, Is.EqualTo(1f));
            Assert.That(clamped.Brake, Is.True);

            var invalid = new WheelchairCommand(float.NaN, float.PositiveInfinity);
            Assert.That(invalid.Throttle, Is.Zero);
            Assert.That(invalid.Steering, Is.Zero);
        }

        [Test]
        public void StickDeadZoneSuppressesDriftAndRescalesTravel()
        {
            Assert.That(WheelchairCommand.FromStick(new Vector2(0.03f, 0.1f), 0.2f).Throttle, Is.Zero);
            Assert.That(WheelchairCommand.FromStick(new Vector2(0f, -0.6f), 0.2f).Throttle, Is.EqualTo(-0.5f).Within(0.0001f));

            WheelchairCommand diagonal = WheelchairCommand.FromStick(new Vector2(1f, 1f), 0.2f);
            Assert.That(new Vector2(diagonal.Steering, diagonal.Throttle).magnitude, Is.EqualTo(1f).Within(0.0001f));
        }
    }
}
