using UnityEngine;

namespace WheelchairVR
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(WheelchairController))]
    public sealed class JoystickVisual : MonoBehaviour
    {
        [SerializeField] private Transform lever;
        [SerializeField, Range(0f, 45f)] private float maxAngle = 18f;
        [SerializeField, Min(1f)] private float degreesPerSecond = 180f;

        private WheelchairController controller;
        private Quaternion neutralRotation;
        private bool hasLever;

        private void OnEnable()
        {
            controller = GetComponent<WheelchairController>();
            hasLever = lever != null && lever.parent != null;
            if (hasLever)
                neutralRotation = lever.localRotation;
        }

        private void LateUpdate()
        {
            if (!hasLever || lever == null)
                return;

            WheelchairCommand command = controller.CurrentCommand;
            Vector2 stick = Vector2.ClampMagnitude(new Vector2(command.Steering, command.Throttle), 1f);
            Quaternion target = neutralRotation;
            if (stick.sqrMagnitude > 0f)
            {
                // Express the chair axes in the imported lever parent space.
                Vector3 chairAxis = new Vector3(stick.y, 0f, -stick.x);
                Vector3 leverAxis = lever.parent.InverseTransformDirection(transform.TransformDirection(chairAxis));
                target = Quaternion.AngleAxis(maxAngle * stick.magnitude, leverAxis) * neutralRotation;
            }

            lever.localRotation = Quaternion.RotateTowards(lever.localRotation, target, degreesPerSecond * Time.deltaTime);
        }

        private void OnDisable()
        {
            if (hasLever && lever != null)
                lever.localRotation = neutralRotation;
            hasLever = false;
        }
    }
}
