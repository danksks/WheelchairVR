using UnityEngine;
using UnityEngine.InputSystem;

namespace WheelchairVR
{
    [DisallowMultipleComponent]
    public sealed class DesktopInput : MonoBehaviour, IWheelchairInput
    {
        private InputAction throttle;
        private InputAction steering;
        private InputAction brake;

        private void OnEnable()
        {
            throttle = new InputAction("Wheelchair Throttle");
            throttle.AddCompositeBinding("1DAxis")
                .With("Negative", "<Keyboard>/s")
                .With("Positive", "<Keyboard>/w");

            steering = new InputAction("Wheelchair Steering");
            steering.AddCompositeBinding("1DAxis")
                .With("Negative", "<Keyboard>/a")
                .With("Positive", "<Keyboard>/d");

            brake = new InputAction("Wheelchair Brake", InputActionType.Button, "<Keyboard>/space");
            throttle.Enable();
            steering.Enable();
            brake.Enable();
        }

        private void OnDisable()
        {
            throttle?.Dispose();
            steering?.Dispose();
            brake?.Dispose();
            throttle = null;
            steering = null;
            brake = null;
        }

        public WheelchairCommand ReadCommand()
        {
            if (!isActiveAndEnabled || throttle == null)
                return default;

            return new WheelchairCommand(throttle.ReadValue<float>(), steering.ReadValue<float>(), brake.IsPressed());
        }
    }
}
