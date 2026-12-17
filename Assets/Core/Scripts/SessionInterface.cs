using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace WheelchairVR
{
    [DisallowMultipleComponent]
    public sealed class SessionInterface : MonoBehaviour
    {
        private const int PageSize = 5;
        private const float SliderWidth = .44f;

        [SerializeField] private GameSession session;
        [SerializeField] private WheelchairController chair;
        [SerializeField] private EverydayRoute route;
        [SerializeField] private XRInput xr;
        [SerializeField] private Camera viewCamera;
        [SerializeField] private TMP_FontAsset font;
        [SerializeField] private Shader unlitShader;

        private sealed class MenuButton
        {
            public BoxCollider Hit;
            public MeshRenderer Face;
            public TMP_Text Label;
            public Action Invoke;
        }

        private sealed class VolumeSlider
        {
            public BoxCollider Hit;
            public MeshRenderer Track;
            public Transform Fill;
            public Transform Thumb;
            public TMP_Text Label;
            public string Caption;
        }

        private readonly VolumeSlider[] sliders = new VolumeSlider[3];
        private AdaptiveAudio audio;
        private InteractionHighlights outlines;
        private int draggedSlider = -1;
        private readonly MenuButton[] buttons = new MenuButton[PageSize + 3];
        private readonly List<EverydayItem> recoveryItems = new();
        private readonly Dictionary<EverydayItemKind, int> recoveryOrdinal = new();
        private readonly Dictionary<EverydayItemKind, int> recoveryTotal = new();
        private Transform uiRoot;
        private Transform menu;
        private Transform hud;
        private Transform hint;
        private TMP_Text title;
        private TMP_Text panelText;
        private TMP_Text hudTitle;
        private TMP_Text hudText;
        private TMP_Text hudProgress;
        private TMP_Text noticeTitle;
        private TMP_Text noticeHelp;
        private Transform hintBackground;
        private TMP_Text hintText;
        private Transform intro;
        private Transform menuBackground;
        private bool noteSeen;
        private bool taskListOpen;
        private float introUntil;
        private EverydayItem droppedItem;
        private float dropOriginY;
        private float dropCheckAt;
        private float dropCheckUntil;
        private float recoveryNoticeUntil;
        private string recoveryTitle;
        private bool compactHud;
        private bool repositionHud;
        private bool snapHud;
        private Vector3 hudAnchorOrigin;
        private Vector3 hudAnchorForward;
        private Pose hudTarget;
        private Transform hudBackground;
        private LineRenderer pointer;
        private Mesh quad;
        private Material background;
        private Material button;
        private Material highlight;
        private Material sliderAccent;
        private InputAction pauseAction;
        private InputAction expandAction;
        private InputAction confirmAction;
        private int buttonCount;
        private int selected;
        private int recoveryPage;
        private float refreshAfter;
        private (DayTask? task, bool compact, (bool, bool, bool, bool, int, int) values)? lastHud;
        private float controlNoticeUntil;
        private bool hasPaused;
        private DaySessionState lastState;
        private string checkMark;

        private void OnEnable()
        {
            pauseAction = AddButtonAction("Pause", "<XRController>{RightHand}/{SecondaryButton}");
            expandAction = AddButtonAction("Expand tasks", "<XRController>{LeftHand}/{SecondaryButton}");
            confirmAction = AddButtonAction("Select menu", "<XRController>{RightHand}/{TriggerButton}");
            audio = chair.GetComponent<AdaptiveAudio>();
            outlines = GetComponent<InteractionHighlights>();
            outlines?.Initialize(route, unlitShader);
            lastHud = null;
            lastState = DaySessionState.MainMenu;
            hasPaused = false;
            controlNoticeUntil = 0f;
            BuildView();
            session.StateChanged += OnStateChanged;
            route.ItemDropped += OnItemDropped;
            OnStateChanged();
        }

        private void OnDisable()
        {
            session.StateChanged -= OnStateChanged;
            route.ItemDropped -= OnItemDropped;
            outlines?.Hide();
            pauseAction?.Dispose();
            expandAction?.Dispose();
            confirmAction?.Dispose();
            if (uiRoot != null)
            {
                uiRoot.gameObject.SetActive(false);
                Destroy(uiRoot.gameObject);
            }
            Destroy(quad);
            Destroy(background);
            Destroy(button);
            Destroy(highlight);
            Destroy(sliderAccent);
        }

        private static InputAction AddButtonAction(string name, string binding)
        {
            var action = new InputAction(name, InputActionType.Button, binding);
            action.Enable();
            return action;
        }

        private void Update()
        {
            var keyboard = Keyboard.current;
            bool vr = chair.Mode == WheelchairController.InputMode.XR;
            if (keyboard?.escapeKey.wasPressedThisFrame == true || (vr && pauseAction.WasPressedThisFrame()))
            {
                var previous = session.State;
                session.TogglePause();
                if (previous != session.State)
                    return;
            }

            if (session.IsRunning)
            {
                if (route.TaskNoteRead &&
                    (keyboard?.uKey.wasPressedThisFrame == true || (vr && expandAction.WasPressedThisFrame())))
                {
                    taskListOpen = !taskListOpen;
                    repositionHud = snapHud = taskListOpen;
                    refreshAfter = 0f;
                }
                return;
            }

            int controlCount = buttonCount + (HasVolumeSliders ? sliders.Length : 0);
            if (controlCount == 0)
                return;

            if (keyboard?.pageUpKey.wasPressedThisFrame == true)
                selected = (selected + controlCount - 1) % controlCount;
            else if (keyboard?.pageDownKey.wasPressedThisFrame == true)
                selected = (selected + 1) % controlCount;

            int pointed = PointAtControl(vr, controlCount, out float sliderValue);
            for (int i = 0; i < buttonCount; i++)
                buttons[i].Face.sharedMaterial = pointed == i || selected == i ? highlight : button;
            if (HasVolumeSliders)
            {
                for (int i = 0; i < sliders.Length; i++)
                    sliders[i].Track.sharedMaterial = pointed == buttonCount + i || selected == buttonCount + i
                        ? highlight : button;
            }

            bool pressed = vr
                ? confirmAction.WasPressedThisFrame() || (xr.IsSimulated && keyboard?.tKey.wasPressedThisFrame == true)
                : Mouse.current?.leftButton.wasPressedThisFrame == true;
            bool held = vr
                ? confirmAction.IsPressed() || (xr.IsSimulated && keyboard?.tKey.isPressed == true)
                : Mouse.current?.leftButton.isPressed == true;
            if (!held)
                draggedSlider = -1;

            if (HasVolumeSliders && selected >= buttonCount)
            {
                float step = keyboard?.leftArrowKey.wasPressedThisFrame == true ? -.05f
                    : keyboard?.rightArrowKey.wasPressedThisFrame == true ? .05f : 0f;
                if (step != 0f)
                {
                    int index = selected - buttonCount;
                    SetSlider(index, audio.GetVolume((AdaptiveAudio.VolumeChannel)index) + step);
                    audio.PlayInterfaceClick();
                }
            }

            if (keyboard?.enterKey.wasPressedThisFrame == true && selected < buttonCount)
                ActivateButton(selected);
            else if (pointed >= 0 && pointed < buttonCount && pressed)
                ActivateButton(pointed);
            else if (pointed >= buttonCount)
            {
                int index = pointed - buttonCount;
                if (pressed)
                {
                    selected = pointed;
                    draggedSlider = index;
                    SetSlider(index, sliderValue);
                    audio.PlayInterfaceClick();
                }
                else if (draggedSlider == index)
                    SetSlider(index, sliderValue);
            }
        }

        private bool HasVolumeSliders => audio != null && session.State == DaySessionState.Paused;

        private void ActivateButton(int index)
        {
            audio?.PlayInterfaceClick();
            buttons[index].Invoke?.Invoke();
        }

        private int PointAtControl(bool vr, int controlCount, out float sliderValue)
        {
            sliderValue = 0f;
            Ray ray;
            if (vr && xr.RightHand.HasTracking)
            {
                var hand = xr.RightHand.transform;
                ray = new Ray(hand.position, hand.forward);
            }
            else if (!vr && Mouse.current != null)
                ray = viewCamera.ScreenPointToRay(Mouse.current.position.ReadValue());
            else
            {
                pointer.enabled = false;
                return -1;
            }

            int hitControl = -1;
            float closest = 3.5f;
            for (int i = 0; i < controlCount; i++)
            {
                BoxCollider target = i < buttonCount ? buttons[i].Hit : sliders[i - buttonCount].Hit;
                if (!target.Raycast(ray, out RaycastHit hit, closest))
                    continue;

                closest = hit.distance;
                hitControl = i;
                if (i >= buttonCount)
                    sliderValue = Mathf.Clamp01(.5f + target.transform.InverseTransformPoint(hit.point).x / SliderWidth);
            }

            pointer.enabled = vr && menu.gameObject.activeSelf;
            if (pointer.enabled)
            {
                pointer.SetPosition(0, ray.origin);
                pointer.SetPosition(1, ray.GetPoint(hitControl >= 0 ? closest : 1.65f));
            }

            return hitControl;
        }

        private void LateUpdate()
        {
            var head = viewCamera.transform;
            if (session.IsRunning)
            {
                if (route.TaskNoteRead && !noteSeen)
                {
                    noteSeen = true;
                    taskListOpen = true;
                    introUntil = Time.unscaledTime + 5.2f;
                    repositionHud = snapHud = true;
                    refreshAfter = 0f;
                }

                hud.gameObject.SetActive(taskListOpen);
                if (taskListOpen)
                {
                    PositionHud(head);
                    if (Time.unscaledTime >= refreshAfter)
                    {
                        RefreshHud();
                        refreshAfter = Time.unscaledTime + .12f;
                    }
                }

                RefreshNotice(head);

                RefreshHint(head);
            }
            else if (menu.gameObject.activeSelf)
            {
                Vector3 toMenu = menu.position - head.position;
                if (toMenu.sqrMagnitude > 6f || Vector3.Dot(head.forward, toMenu.normalized) < .68f)
                    CenterMenu();
            }
        }

        private enum InputView { Desktop, Simulator, Quest }

        private InputView CurrentInputView => chair.Mode == WheelchairController.InputMode.Desktop ? InputView.Desktop :
            xr.UsesSimulatorControls ? InputView.Simulator : InputView.Quest;
        private string TaskListHint => CurrentInputView == InputView.Quest ?
            "Y слева — скрыть или открыть список" : "U — скрыть или открыть список";
        private string PauseKey => CurrentInputView == InputView.Quest ? "B" : "Esc";

        private static string ControlsFor(InputView input) => input switch
        {
            InputView.Desktop =>
                "W A S D — ехать. Пробел — тормоз.\n" +
                "F — взять или положить. Q — уронить. E — дверь.\n" +
                "R — сканировать. Enter — оплатить. 1-3 — убрать позиции.\n" +
                "Esc — пауза / продолжить. U — список. ЛКМ — выбор в меню.",
            InputView.Simulator =>
                "[ / ] — выбрать руку. W A S D и Q / E — двигать её.\n" +
                "F / G — включить или отпустить хват слева / справа.\n" +
                "Захватите джойстик справа, езжайте I J K L.\n" +
                "Потяните взятую ручку двери. Касса — хват у кнопки.\n" +
                "U — список. Esc — пауза, продолжить или назад.\n" +
                "T — правый курок в меню. Enter — выбор.",
            _ =>
                "Джойстик — удерживайте правый Grip.\n" +
                "Езда — правый стик. Касса — Grip у кнопки.\n" +
                "Grip у предмета — взять. Отпустите Grip.\n" +
                "Дверь — возьмите ручку Grip и потяните.\n" +
                "Сканер — поднесите товар.\n" +
                "Правый Trigger — выбор. Y слева — список.\n" +
                "B справа — пауза / продолжить. B — назад."
        };

        private static string RefrigeratorHelp(InputView input) => input switch
        {
            InputView.Desktop => "E — открыть холодильник",
            InputView.Simulator => "F / G — схватите ручку\nПотяните на себя",
            _ => "Grip — схватите ручку\nПотяните на себя"
        };

        private void PositionHud(Transform head)
        {
            float speed = chair.Telemetry.PlanarSpeed;
            bool compact = speed > (compactHud ? .12f : .22f);
            if (compact != compactHud)
            {
                compactHud = compact;
                repositionHud = true;
                refreshAfter = 0f;
            }

            Vector3 forward = PanelForward(head);
            if (repositionHud || (head.position - hudAnchorOrigin).sqrMagnitude > .32f * .32f ||
                Vector3.Dot(hudAnchorForward, forward) < .94f)
            {
                hudAnchorOrigin = head.position;
                hudAnchorForward = forward;
                hudTarget = TaskPanelPose(head.position, forward, compactHud);
                repositionHud = false;
            }

            float t = snapHud ? 1f : 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime);
            hud.SetPositionAndRotation(Vector3.Lerp(hud.position, hudTarget.position, t),
                Quaternion.Slerp(hud.rotation, hudTarget.rotation, t));
            snapHud = false;
        }

        private Vector3 PanelForward(Transform head)
        {
            Vector3 forward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            return forward.sqrMagnitude > .01f ? forward.normalized : chair.transform.forward;
        }

        private static Pose TaskPanelPose(Vector3 head, Vector3 forward, bool compact)
        {
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            Vector3 offset = forward * 1.72f - right * (compact ? .83f : .49f) -
                Vector3.up * (compact ? .36f : .26f);
            return new Pose(head + offset, Quaternion.LookRotation(Vector3.ProjectOnPlane(offset, Vector3.up)));
        }

        private void OnItemDropped(EverydayItem item)
        {
            if (Time.unscaledTime < recoveryNoticeUntil)
                return;

            droppedItem = item;
            dropOriginY = item.transform.position.y;
            dropCheckAt = Time.unscaledTime + .18f;
            dropCheckUntil = Time.unscaledTime + 3.3f;
        }

        private void RefreshNotice(Transform head)
        {
            float now = Time.unscaledTime;
            if (droppedItem != null)
            {
                if (!droppedItem.isActiveAndEnabled || droppedItem.RestingPlace != null ||
                    route.IsHolding(droppedItem) || (now >= dropCheckUntil && now >= recoveryNoticeUntil))
                {
                    droppedItem = null;
                    recoveryNoticeUntil = 0f;
                }
                else if (recoveryNoticeUntil == 0f && now >= dropCheckAt &&
                    FellNearTheGround(dropOriginY, droppedItem.transform.position.y, chair.transform.position.y))
                {
                    recoveryNoticeUntil = now + 4f;
                    recoveryTitle = ItemLabel(droppedItem) + " — можно вернуть";
                }
            }

            bool opening = noteSeen && now < introUntil;
            bool recovery = droppedItem != null && now < recoveryNoticeUntil;
            bool pauseHelp = !hasPaused && now < controlNoticeUntil;
            bool regrab = hasPaused && now < controlNoticeUntil && xr.NeedsJoystickRegrab;
            intro.gameObject.SetActive(opening || recovery || pauseHelp || regrab);
            if (!intro.gameObject.activeSelf)
                return;

            if (recovery)
            {
                noticeTitle.text = recoveryTitle;
                noticeHelp.text = CurrentInputView == InputView.Quest ?
                    "B, затем «Вернуть предмет»" : "Esc, затем «Вернуть предмет»";
            }
            else if (opening)
            {
                noticeTitle.text = pauseHelp ? "B — пауза / продолжить\nПравая рука" :
                    "Сегодня до ужина нужно\nуспеть сделать много дел";
                noticeHelp.text = TaskListHint;
            }
            else if (regrab)
            {
                noticeTitle.text = "Снова захватите джойстик";
                noticeHelp.text = CurrentInputView == InputView.Quest ? "Удерживайте правый Grip" : "G — хват правой руки";
            }
            else
            {
                noticeTitle.text = "B — пауза / продолжить";
                noticeHelp.text = "Правая рука";
            }
            Vector3 forward = PanelForward(head);
            intro.SetPositionAndRotation(head.position + forward * 1.65f - Vector3.up * .52f,
                Quaternion.LookRotation(forward));
        }

        private static bool FellNearTheGround(float releaseY, float currentY, float chairY) =>
            releaseY - currentY >= .12f && currentY <= chairY + .32f;

        private void OnStateChanged()
        {
            draggedSlider = -1;
            bool running = session.IsRunning;
            if (session.State == DaySessionState.Paused)
            {
                hasPaused = true;
                controlNoticeUntil = 0f;
            }
            else if (running)
            {
                if (lastState == DaySessionState.MainMenu && !hasPaused && CurrentInputView == InputView.Quest)
                    controlNoticeUntil = Time.unscaledTime + 8f;
                else if (lastState == DaySessionState.Paused)
                    controlNoticeUntil = Time.unscaledTime + 4f;
            }

            lastState = session.State;
            if (running && !route.TaskNoteRead)
            {
                noteSeen = taskListOpen = false;
                introUntil = 0f;
                compactHud = false;
                droppedItem = null;
                recoveryNoticeUntil = 0f;
            }

            hud.gameObject.SetActive(running && taskListOpen);
            intro.gameObject.SetActive(false);
            hint.gameObject.SetActive(false);
            outlines?.Hide();
            menu.gameObject.SetActive(!running);
            pointer.enabled = false;
            if (running)
            {
                repositionHud = snapHud = taskListOpen;
                refreshAfter = 0f;
            }
            else
            {
                recoveryPage = 0;
                CenterMenu();
                RefreshMenu();
            }
        }

        private void CenterMenu()
        {
            var head = viewCamera.transform;
            Vector3 direction = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            if (direction.sqrMagnitude < .01f)
                direction = chair.transform.forward;
            direction.Normalize();
            menu.SetPositionAndRotation(head.position + direction * 1.58f - Vector3.up * .09f,
                Quaternion.LookRotation(direction, Vector3.up));
            Physics.SyncTransforms();
        }

        private void RefreshMenu()
        {
            buttonCount = selected = 0;
            panelText.text = string.Empty;
            menuBackground.localPosition = Vector3.zero;
            menuBackground.localScale = new Vector3(.98f, .88f, 1f);
            panelText.rectTransform.localPosition = new Vector3(0f, .033f, -.009f);
            panelText.rectTransform.sizeDelta = new Vector2(.84f, .46f);
            panelText.alignment = TextAlignmentOptions.TopLeft;
            switch (session.State)
            {
                case DaySessionState.MainMenu:
                    title.text = string.Empty;
                    menuBackground.localScale = new Vector3(.86f, .29f, 1f);
                    panelText.rectTransform.localPosition = new Vector3(0f, .112f, -.009f);
                    panelText.rectTransform.sizeDelta = new Vector2(.80f, .046f);
                    panelText.alignment = TextAlignmentOptions.Midline;
                    panelText.text = CurrentInputView switch
                    {
                        InputView.Quest => "Правый Trigger — выбрать",
                        InputView.Simulator => "T или Enter — выбрать",
                        _ => "ЛКМ или Enter — выбрать"
                    };
                    AddButton("Начать день", () =>
                    {
                        session.StartDay();
                        if (session.WaitingForSeatTracking)
                            panelText.text = "Проверьте трекинг и взгляд";
                    }, .047f);
                    AddButton("Выйти", session.Quit, -.047f);
                    break;
                case DaySessionState.Paused:
                    title.text = "Пауза";
                    AddButton("Продолжить", session.Resume);
                    AddButton("Управление", session.ShowControls);
                    AddButton("Вернуть предмет", session.ShowRecovery);
                    AddButton("Завершить день", session.AbandonDay);
                    break;
                case DaySessionState.Controls:
                    title.text = "Управление";
                    panelText.text = ControlsFor(CurrentInputView);
                    AddButton(PauseKey + " — назад", session.BackToPause, -.322f);
                    break;
                case DaySessionState.Recovery:
                    title.text = "Вернуть предмет";
                    panelText.rectTransform.localPosition = new Vector3(0f, -.402f, -.009f);
                    panelText.rectTransform.sizeDelta = new Vector2(.80f, .038f);
                    panelText.alignment = TextAlignmentOptions.Midline;
                    FillRecoveryMenu();
                    break;
                case DaySessionState.Success:
                    title.text = "Все дела выполнены";
                    break;
            }

            for (int i = buttonCount; i < buttons.Length; i++)
                buttons[i].Hit.gameObject.SetActive(false);
            for (int i = 0; i < sliders.Length; i++)
            {
                sliders[i].Hit.gameObject.SetActive(HasVolumeSliders);
                if (HasVolumeSliders)
                    RefreshSlider(i);
            }

            Physics.SyncTransforms();
        }

        private void SetSlider(int index, float value)
        {
            audio.SetVolume((AdaptiveAudio.VolumeChannel)index, value);
            RefreshSlider(index);
        }

        private void RefreshSlider(int index)
        {
            var slider = sliders[index];
            float value = audio.GetVolume((AdaptiveAudio.VolumeChannel)index);
            slider.Fill.localPosition = new Vector3((value - 1f) * SliderWidth * .5f, 0f, -.002f);
            slider.Fill.localScale = new Vector3(Mathf.Max(.001f, value * SliderWidth), .025f, 1f);
            slider.Thumb.localPosition = new Vector3((value - .5f) * SliderWidth, 0f, -.004f);
            slider.Label.text = slider.Caption + "  " + Mathf.RoundToInt(value * 100f) + "%";
        }

        private void FillRecoveryMenu()
        {
            recoveryItems.Clear();
            recoveryOrdinal.Clear();
            recoveryTotal.Clear();
            foreach (EverydayItem item in route.RecoverableItems)
            {
                recoveryItems.Add(item);
                recoveryTotal.TryGetValue(item.Kind, out int count);
                recoveryTotal[item.Kind] = count + 1;
            }

            int start = recoveryPage * PageSize;
            for (int i = 0; i < recoveryItems.Count && i < start + PageSize; i++)
            {
                EverydayItem item = recoveryItems[i];
                recoveryOrdinal.TryGetValue(item.Kind, out int ordinal);
                recoveryOrdinal[item.Kind] = ++ordinal;
                if (i < start)
                    continue;

                string label = ItemLabel(item);
                if (recoveryTotal[item.Kind] > 1)
                    label += " " + ordinal;
                if (route.Shopping.GetScannedItem(item.Kind) == item)
                    label += route.Shopping.Paid ? " (оплачен)" : " (в чеке)";
                string place = route.RecoveryPlace(item);
                AddButton(label + " — " + place, () =>
                {
                    bool recovered = route.TryRecoverItem(item);
                    RefreshMenu();
                    panelText.text = recovered ? "Возврат — " + place : "Предмет недоступен";
                });
                buttons[buttonCount - 1].Label.fontSize = .32f;
            }

            if (start + PageSize < recoveryItems.Count)
                AddButton("Следующая страница", () => { recoveryPage++; RefreshMenu(); });
            if (start > 0)
                AddButton("Предыдущая страница", () => { recoveryPage--; RefreshMenu(); });
            AddButton(PauseKey + " — назад", session.BackToPause);
        }

        private string ItemLabel(EverydayItem item)
        {
            if (route.Shopping.PurchaseBag.gameObject == item.gameObject)
                return "Пакет покупок";
            return item.Kind switch
            {
                EverydayItemKind.Mug => "Кружка",
                EverydayItemKind.Book => "Книга",
                EverydayItemKind.Bag => "Сумка",
                EverydayItemKind.Letter => "Письмо",
                EverydayItemKind.Waste => "Пакет для мусора",
                EverydayItemKind.Bread => "Хлеб",
                EverydayItemKind.Milk => "Молоко",
                EverydayItemKind.Apples => "Яблоко",
                EverydayItemKind.Basket => "Корзина",
                EverydayItemKind.WastePaper => "Бумага",
                EverydayItemKind.WasteCarton => "Картон",
                _ => item.DisplayName
            };
        }

        private void AddButton(string label, Action action, float y = float.NaN)
        {
            var target = buttons[buttonCount];
            target.Hit.transform.localPosition = new Vector3(0f,
                float.IsNaN(y) ? .266f - buttonCount * .083f : y, -.014f);
            target.Hit.gameObject.SetActive(true);
            target.Label.fontSize = .46f;
            target.Label.text = label;
            target.Invoke = action;
            buttonCount++;
        }

        private void RefreshHud()
        {
            var checkout = route.Shopping;
            DayTask? task = route.FirstIncompleteTask;
            int scanned = task == DayTask.BuyGroceries ? Count(checkout.BreadScanned, checkout.MilkScanned, checkout.AppleScanned) : 0;
            int packed = task == DayTask.BuyGroceries ? Count(checkout.BreadPacked, checkout.MilkPacked, checkout.ApplePacked) : 0;
            var (first, second, third, fourth, currentCount, totalCount) = task switch
            {
                DayTask.TidyHome => (route.BookPlaced, route.MugPlaced, route.WastePacked, false, route.WastePackedCount, route.WasteRequired),
                DayTask.TakeOutWaste => (route.WastePacked, route.WasteDisposed, false, false, 0, 0),
                DayTask.BuyGroceries => (scanned == 3, checkout.Paid, packed == 3, checkout.BagCollected, scanned, packed),
                _ => (route.MilkPlaced, route.ApplePlaced, route.BreadPlaced, false, 0, 0)
            };
            var snapshot = (task, compactHud, (first, second, third, fourth, currentCount, totalCount));
            if (lastHud == snapshot)
                return;
            lastHud = snapshot;

            string name;
            string details;
            string progress;
            switch (task)
            {
                case DayTask.TidyHome:
                    name = "Прибраться дома";
                    details = Row(first, "Книга на полке") + Row(second, "Кружка в раковине") +
                        Row(third, $"Мусор в пакете {currentCount}/{totalCount}");
                    progress = Count(first, second, third) + "/3";
                    break;
                case DayTask.TakeOutWaste:
                    name = "Вынести мусор";
                    details = Row(first, "Пакет собран") + Row(second, "Пакет в контейнере");
                    progress = Count(first, second) + "/2";
                    break;
                case DayTask.BuyGroceries:
                    name = "Купить продукты";
                    details = Row(first, $"Просканировано {currentCount}/3") + Row(second, "Покупки оплачены") +
                        Row(third, $"В пакете {totalCount}/3") + Row(fourth, "Пакет забран");
                    progress = Count(first, second, third, fourth) + "/4";
                    break;
                default:
                    name = "Подготовиться к ужину";
                    details = Row(first, "Молоко в холодильнике") + Row(second, "Яблоко в миске") +
                        Row(third, "Хлеб на столе");
                    progress = Count(first, second, third) + "/3";
                    break;
            }

            hudTitle.text = name;
            hudProgress.text = progress;
            hudText.text = compactHud ? string.Empty : details.TrimEnd();
            hudBackground.localPosition = new Vector3(0f, compactHud ? .093f : -.035f, 0f);
            hudBackground.localScale = new Vector3(.77f, compactHud ? .095f : .344f, 1f);
        }

        private string Row(bool done, string text) => (done ? checkMark : "—") + " " + text + "\n";
        private static int Count(bool a, bool b, bool c = false, bool d = false) =>
            (a ? 1 : 0) + (b ? 1 : 0) + (c ? 1 : 0) + (d ? 1 : 0);

        private void RefreshHint(Transform head)
        {
            Transform target = route.HintTarget(out string caption, out bool placement);
            outlines?.Refresh(head.position, placement ? target : null);
            bool fridgeHandle = target != null && target == route.RefrigeratorHandle;
            if (fridgeHandle)
                caption = RefrigeratorHelp(CurrentInputView);
            else if (target != null && target == route.Shopping?.CheckoutMarker)
                caption = CurrentInputView switch
                {
                    InputView.Quest => "Касса — Grip у кнопки",
                    InputView.Simulator => "Касса — F / G у кнопки",
                    _ => "Касса — Enter / 1–3"
                };
            if (target == null)
            {
                hint.gameObject.SetActive(false);
                return;
            }

            bool mount = target == route.BagMountHint;
            bool product = target.TryGetComponent(out EverydayItem item) && route.Shopping?.IsProduct(item) == true;
            Vector3 point = target.position + Vector3.up * (mount ? .09f : fridgeHandle ? .17f : product ? .18f : .24f);
            Vector3 direction = point - head.position;
            if (mount && direction.sqrMagnitude < .64f)
            {
                direction = direction.normalized * .80f;
                point = head.position + direction;
            }
            bool show = mount || (!product || !compactHud && chair.Telemetry.PlanarSpeed < .22f) &&
                direction.sqrMagnitude >= .36f && direction.sqrMagnitude <= (product ? 7f : 20.25f) &&
                Vector3.Dot(head.forward, direction.normalized) > (product ? .72f : .52f) &&
                !Physics.Raycast(head.position, direction.normalized, Mathf.Max(0f, direction.magnitude - .22f),
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            hint.gameObject.SetActive(show);
            if (show)
            {
                hint.SetPositionAndRotation(point, Quaternion.LookRotation(direction, Vector3.up));
                hintText.text = caption;
                hintText.color = product ? new Color(.78f, .86f, .83f) : new Color(.94f, .96f, .95f);
                hintText.fontSize = product ? .30f : .34f;
                bool twoLines = fridgeHandle && CurrentInputView != InputView.Desktop;
                hintText.rectTransform.sizeDelta = new Vector2(fridgeHandle ? .62f : .49f, twoLines ? .090f : .055f);
                hintBackground.localScale = new Vector3(fridgeHandle ? .65f : product ? .42f : .53f, twoLines ? .106f : .066f, 1f);
            }
        }

        private void BuildView()
        {
            checkMark = font.HasCharacter('✓') ? "✓" : "√";
            uiRoot = CreateNode("Game Interface", transform);
            quad = new Mesh { name = "Interface Quad" };
            quad.vertices = new[]
            {
                new Vector3(-.5f, -.5f), new Vector3(-.5f, .5f),
                new Vector3(.5f, .5f), new Vector3(.5f, -.5f)
            };
            quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            quad.RecalculateNormals();
            background = Paint(new Color(.038f, .064f, .077f));
            button = Paint(new Color(.100f, .163f, .180f));
            highlight = Paint(new Color(.157f, .291f, .286f));
            sliderAccent = Paint(new Color(.57f, .80f, .70f));
            menu = CreateNode("Session Menu", uiRoot);
            menuBackground = Plate("Panel", menu, Vector3.zero, new Vector2(.98f, .88f), background);
            title = Text("Title", menu, new Vector3(0f, .356f, -.008f), new Vector2(.90f, .09f), .69f, TextAlignmentOptions.Midline);
            title.fontStyle = FontStyles.Bold;
            Plate("Header rule", menu, new Vector3(0f, .312f, -.004f), new Vector2(.76f, .004f), sliderAccent);
            panelText = Text("Message", menu, new Vector3(0f, .033f, -.009f), new Vector2(.84f, .46f), .385f, TextAlignmentOptions.TopLeft);
            for (int i = 0; i < buttons.Length; i++)
            {
                var root = CreateNode("Menu item", menu);
                var hit = root.gameObject.AddComponent<BoxCollider>();
                hit.isTrigger = true;
                hit.size = new Vector3(.76f, .067f, .03f);
                buttons[i] = new MenuButton
                {
                    Hit = hit,
                    Face = Plate("Face", root, Vector3.zero, new Vector2(.76f, .067f), button).GetComponent<MeshRenderer>(),
                    Label = Text("Label", root, new Vector3(0f, 0f, -.004f), new Vector2(.74f, .059f), .46f, TextAlignmentOptions.Midline)
                };
            }

            string[] captions = { "Общая", "Музыка", "Эффекты" };
            for (int i = 0; i < sliders.Length; i++)
            {
                var root = CreateNode(captions[i], menu);
                root.localPosition = new Vector3(.173f, -.101f - i * .108f, -.014f);
                var hit = root.gameObject.AddComponent<BoxCollider>();
                hit.isTrigger = true;
                hit.size = new Vector3(SliderWidth, .075f, .030f);
                sliders[i] = new VolumeSlider
                {
                    Hit = hit,
                    Caption = captions[i],
                    Track = Plate("Track", root, Vector3.zero, new Vector2(SliderWidth, .043f), button).GetComponent<MeshRenderer>(),
                    Fill = Plate("Fill", root, Vector3.zero, new Vector2(SliderWidth, .025f), sliderAccent),
                    Thumb = Plate("Thumb", root, Vector3.zero, new Vector2(.015f, .057f), sliderAccent),
                    Label = Text("Volume", root, new Vector3(-.395f, 0f, -.004f), new Vector2(.31f, .066f),
                        .40f, TextAlignmentOptions.MidlineLeft)
                };
                root.gameObject.SetActive(false);
            }
            hud = CreateNode("Task HUD", uiRoot);
            hudBackground = Plate("Task background", hud, Vector3.zero, new Vector2(.73f, .34f), background);
            hudTitle = Text("Current task", hud, new Vector3(-.054f, .091f, -.005f), new Vector2(.60f, .068f), .47f, TextAlignmentOptions.MidlineLeft);
            hudTitle.fontStyle = FontStyles.Bold;
            hudProgress = Text("Progress", hud, new Vector3(.303f, .091f, -.005f), new Vector2(.10f, .068f), .40f, TextAlignmentOptions.MidlineRight);
            hudProgress.color = new Color(.63f, .83f, .73f);
            hudText = Text("Task steps", hud, new Vector3(.006f, -.067f, -.006f), new Vector2(.71f, .232f), .42f, TextAlignmentOptions.TopLeft);
            intro = CreateNode("Session Notice", uiRoot);
            Plate("Notice background", intro, Vector3.zero, new Vector2(.84f, .194f), background);
            noticeTitle = Text("Notice heading", intro, new Vector3(0f, .037f, -.005f), new Vector2(.79f, .096f),
                .40f, TextAlignmentOptions.Midline);
            noticeHelp = Text("Notice keys", intro, new Vector3(0f, -.056f, -.005f), new Vector2(.79f, .041f),
                .34f, TextAlignmentOptions.Midline);
            noticeHelp.color = new Color(.63f, .83f, .73f);
            hint = CreateNode("Context Hint", uiRoot);
            hintBackground = Plate("Hint background", hint, Vector3.zero, new Vector2(.53f, .066f), background);
            hintText = Text("Hint caption", hint, new Vector3(0f, 0f, -.004f), new Vector2(.49f, .055f), .32f, TextAlignmentOptions.Midline);
            pointer = CreateNode("Menu pointer", uiRoot).gameObject.AddComponent<LineRenderer>();
            pointer.useWorldSpace = true;
            pointer.sharedMaterial = highlight;
            pointer.positionCount = 2;
            pointer.startWidth = .006f;
            pointer.endWidth = .0025f;
        }

        private Material Paint(Color color)
        {
            var material = new Material(unlitShader);
            material.SetColor("_BaseColor", color);
            return material;
        }

        private static Transform CreateNode(string name, Transform parent)
        {
            var go = new GameObject(name) { layer = 2 };
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        private Transform Plate(string name, Transform parent, Vector3 position, Vector2 size, Material material)
        {
            Transform plate = CreateNode(name, parent);
            plate.localPosition = position;
            plate.localScale = new Vector3(size.x, size.y, 1f);
            plate.gameObject.AddComponent<MeshFilter>().sharedMesh = quad;
            plate.gameObject.AddComponent<MeshRenderer>().sharedMaterial = material;
            return plate;
        }

        private TMP_Text Text(string name, Transform parent, Vector3 position, Vector2 size, float fontSize, TextAlignmentOptions alignment)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshPro)) { layer = 2 };
            go.transform.SetParent(parent, false);
            var text = go.GetComponent<TextMeshPro>();
            text.rectTransform.localPosition = position;
            text.rectTransform.sizeDelta = size;
            text.font = font;
            text.fontSharedMaterial = font.material;
            text.fontSize = fontSize;
            text.alignment = alignment;
            text.color = new Color(.94f, .96f, .95f);
            return text;
        }
    }
}
