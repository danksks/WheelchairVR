using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace WheelchairVR
{
    public enum DayTask { TidyHome, TakeOutWaste, BuyGroceries, PrepareDinner }

    [DisallowMultipleComponent]
    [RequireComponent(typeof(GameplayEvents))]
    public sealed class EverydayRoute : MonoBehaviour
    {
        [Serializable]
        private sealed class Task
        {
            public EverydayItem item;
            public Transform destination;
            [NonSerialized] public bool completed;
        }

        [SerializeField] private Task[] tasks;
        [SerializeField] private EverydayItem letter;
        [SerializeField] private Transform desktopHand;
        [SerializeField] private Transform mailboxHandle;
        [SerializeField] private Transform mailboxFlap;
        [SerializeField] private CarryContainer[] containers;
        [SerializeField] private Transform bagMount;
        [SerializeField] private EverydayItem book;
        [SerializeField] private EverydayItem mug;
        [SerializeField] private CarryContainer wasteBag;
        [SerializeField] private EverydayItem[] wasteItems;
        [SerializeField] private EverydayItem taskNote;
        [SerializeField] private BoxCollider sinkOpening;
        [SerializeField] private BoxCollider binOpening;
        [SerializeField] private GroceryCheckout checkout;
        [SerializeField] private RouteDoor refrigeratorDoor;
        [SerializeField] private BoxCollider milkShelf;
        [SerializeField] private BoxCollider appleBowl;
        [SerializeField] private BoxCollider breadTable;
        [SerializeField] private BoxCollider homeBagLanding;
        [SerializeField] private Transform[] paidRecoverySpots;
        [SerializeField] private float desktopReach = 1.48f;
        [SerializeField] private float placementRadius = .33f;
        [SerializeField] private float mountRadius = .19f;

        private WheelchairController wheelchair;
        private GameplayEvents gameplay;
        private EverydayItem desktopItem;
        private EverydayItem mountedContainer;
        private Quaternion mailboxClosed;
        private bool mailboxOpened;
        private bool pendingNoteRemoval;

        public bool TaskNoteRead { get; private set; }
        internal Transform BagMountHint => bagMount;
        internal Transform RefrigeratorHandle => refrigeratorDoor != null ? refrigeratorDoor.FrontHandle : null;

        internal void NotifyProductScanned(EverydayItem item)
        {
            gameplay.ReportInteraction(MotionEvent.ProductScanned);
            foreach (var interactor in item.interactorsSelecting)
            {
                if (!interactor.transform.TryGetComponent<WheelchairXRHand>(out var hand))
                    continue;

                hand.PulseScan();
                break;
            }
        }

        internal void NotifyCheckoutPaid() => gameplay.ReportInteraction(MotionEvent.CheckoutPaid);

        public bool GameplayEnabled { get; private set; } = true;

        internal void SetGameplayEnabled(bool enabled)
        {
            GameplayEnabled = enabled;
            foreach (Task task in tasks)
                if (task.item != null)
                    task.item.SetGameplayFrozen(!enabled);
        }

        public IEnumerable<EverydayItem> RecoverableItems
        {
            get
            {
                foreach (Task task in tasks)
                    if (task.item != null && task.item != taskNote && task.item.gameObject.activeInHierarchy)
                        yield return task.item;
            }
        }

        public bool BookPlaced => IsAtDestination(book);
        public bool MugPlaced => IsAtDestination(mug);
        public int WasteRequired => wasteItems.Length;
        public int WastePackedCount
        {
            get
            {
                if (WasteDisposed)
                    return WasteRequired;

                int count = 0;
                foreach (EverydayItem item in wasteItems)
                    if (item.Container == wasteBag)
                        count++;
                return count;
            }
        }

        public bool WastePacked => WasteRequired > 0 && WastePackedCount == WasteRequired;
        public bool HomeTidied => BookPlaced && MugPlaced && WastePacked;
        public bool WasteDisposed { get; private set; }
        public bool ShoppingCompleted => checkout != null && checkout.BagCollected;

        public bool MilkPlaced => IsAtDestination(checkout?.GetPaidItem(EverydayItemKind.Milk));
        public bool ApplePlaced => IsAtDestination(checkout?.GetPaidItem(EverydayItemKind.Apples));
        public bool BreadPlaced => IsAtDestination(checkout?.GetPaidItem(EverydayItemKind.Bread));
        public bool DinnerPrepared => MilkPlaced && ApplePlaced && BreadPlaced;
        public bool DayCompleted { get; private set; }
        public GroceryCheckout Shopping => checkout;
        public DayTask? FirstIncompleteTask =>
            !HomeTidied ? DayTask.TidyHome :
            !WasteDisposed ? DayTask.TakeOutWaste :
            !ShoppingCompleted ? DayTask.BuyGroceries :
            !DinnerPrepared ? DayTask.PrepareDinner : (DayTask?)null;

        public event Action DayCompletedSuccessfully;
        internal event Action<EverydayItem> ItemDropped;

        internal bool IsHolding(EverydayItem item) => item.isSelected || desktopItem == item;

        public event Action<EverydayItemKind> TaskCompleted;

        private void Awake()
        {
            wheelchair = GetComponent<WheelchairController>();
            gameplay = GetComponent<GameplayEvents>();
            if (mailboxFlap != null)
                mailboxClosed = mailboxFlap.localRotation;
        }

        private void OnEnable() => ResetProgress();

        public void ResetProgress()
        {
            desktopItem = mountedContainer = null;
            mailboxOpened = false;
            WasteDisposed = DayCompleted = TaskNoteRead = pendingNoteRemoval = false;
            gameplay.ResetRouteCompletion();
            if (mailboxFlap != null)
                mailboxFlap.localRotation = mailboxClosed;
            foreach (Task task in tasks)
            {
                task.completed = false;
                if (task.item != null)
                    task.item.ResetItem();
            }
            wasteBag.gameObject.SetActive(true);
            taskNote.gameObject.SetActive(true);
            if (letter != null)
                letter.gameObject.SetActive(false);
            checkout?.ResetCheckout();
            refrigeratorDoor?.ResetDoor();
        }

        public void OpenMailbox()
        {
            if (!GameplayEnabled || mailboxOpened || mailboxFlap == null || letter == null)
                return;

            mailboxOpened = true;
            mailboxFlap.localRotation = mailboxClosed * Quaternion.Euler(62f, 0f, 0f);
            letter.gameObject.SetActive(true);
            gameplay.ReportInteraction(MotionEvent.MailboxOpened);
        }

        public void NotifyPickedUp(EverydayItem item)
        {
            if (!GameplayEnabled)
                return;

            if (item == taskNote)
            {
                TaskNoteRead = true;
                pendingNoteRemoval = true;
                gameplay.ReportInteraction(MotionEvent.ItemPickedUp);
                if (desktopItem == item)
                    desktopItem = null;
                return;
            }

            checkout?.NotifyPickedUp(item);
            gameplay.ReportInteraction(MotionEvent.ItemPickedUp);
            UpdateProgress();
        }

        private void LateUpdate()
        {
            if (pendingNoteRemoval)
            {
                pendingNoteRemoval = false;
                taskNote.gameObject.SetActive(false);
            }
        }

        internal void NotifyRemoved(EverydayItem item)
        {
            if (mountedContainer == item)
                mountedContainer = null;
        }

        public void PlaceFromHand(EverydayItem item)
        {
            if (!GameplayEnabled || !item.isActiveAndEnabled || item.isSelected)
                return;

            Task task = FindTask(item);
            if (task != null && TryPlace(task, item.PlacementCenter))
                return;

            if (item.TryGetComponent(out CarryContainer bag) && bag.Hangable && TryHang(item, bag))
            {
                gameplay.ReportInteraction(MotionEvent.ItemPlaced);
                return;
            }

            CarryContainer closest = null;
            Pose pose = default;
            float best = float.PositiveInfinity;
            foreach (CarryContainer container in containers)
            {
                if (container != null && container.isActiveAndEnabled &&
                    CanStore(container, item) &&
                    container.TryGetPlacement(item, out Pose candidate, out float score) && score < best)
                {
                    closest = container;
                    pose = candidate;
                    best = score;
                }
            }

            if (closest != null)
                StoreItem(closest, item, pose);
            else
                DropItem(item);
        }

        private bool CanStore(CarryContainer container, EverydayItem item) =>
            (container != wasteBag || IsWaste(item)) &&
            (checkout == null || container != checkout.PurchaseBag || checkout.IsPaidItem(item));

        private void StoreItem(CarryContainer container, EverydayItem item, Pose pose)
        {
            container.Store(item, pose);
            gameplay.ReportInteraction(MotionEvent.ItemPlaced);
            if (container == wasteBag)
                Award(FindTask(item));
            if (checkout != null && container == checkout.PurchaseBag)
                checkout.RefreshPackingDisplay();
        }

        internal void DropItem(EverydayItem item)
        {
            item.ReleaseToWorld();
            if (item != taskNote && item != letter && FindTask(item) != null)
                ItemDropped?.Invoke(item);
        }

        private bool TryHang(EverydayItem item, CarryContainer bag, Transform desktopHandle = null)
        {
            if (mountedContainer != null || !bag.Hangable)
                return false;

            Transform handle = desktopHandle ?? MountHandle(bag);
            if (handle == null)
                return false;

            Vector3 handleOffset = item.transform.InverseTransformPoint(handle.position);
            Quaternion rotation = bag.IsAlternateHandle(handle) ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;
            Vector3 offset = rotation * Vector3.Scale(handleOffset, item.transform.lossyScale);
            item.attachTransform = handle;
            item.AttachAt(bagMount, new Pose(-offset, rotation));
            mountedContainer = item;
            return true;
        }

        private Transform MountHandle(CarryContainer bag) =>
            mountedContainer == null && bag != null && bag.Hangable ? bag.FindHandleNear(bagMount.position, mountRadius) : null;

        private bool IsWaste(EverydayItem item) => Array.IndexOf(wasteItems, item) >= 0;

        private bool TryPlace(Task task, Vector3 releasePosition)
        {
            BoxCollider opening = OpeningFor(task.item, releasePosition);
            Transform destination = opening != null ? opening.transform : task.destination;
            if (destination == null || !IsWithinDestination(destination, opening, releasePosition))
                return false;
            if (opening != null && opening == milkShelf && refrigeratorDoor != null && !refrigeratorDoor.IsOpen)
                return false;

            bool discarding = task.item.gameObject == wasteBag.gameObject;
            if (discarding && (WasteDisposed || !WastePacked))
                return false;

            task.item.RestAt(destination);
            if (discarding)
            {
                WasteDisposed = true;
                task.item.gameObject.SetActive(false);
                gameplay.ReportInteraction(MotionEvent.TrashDisposed);
            }

            gameplay.ReportInteraction(MotionEvent.ItemPlaced);
            if (destination == task.destination && (checkout == null || task.item != checkout.Basket))
                Award(task);
            UpdateProgress();
            return true;
        }

        private void Award(Task task)
        {
            if (task == null || task.completed)
                return;

            task.completed = true;
            gameplay.ReportInteraction(MotionEvent.TaskCompleted);
            TaskCompleted?.Invoke(task.item.Kind);
        }

        private BoxCollider DinnerOpening(EverydayItem item)
        {
            if (checkout == null || !checkout.IsPaidItem(item))
                return null;

            return item.Kind switch
            {
                EverydayItemKind.Milk => milkShelf,
                EverydayItemKind.Apples => appleBowl,
                EverydayItemKind.Bread => breadTable,
                _ => null
            };
        }

        private BoxCollider OpeningFor(EverydayItem item, Vector3 position)
        {
            if (item == mug)
                return sinkOpening;
            if (item.gameObject == wasteBag.gameObject)
                return binOpening;
            if (checkout != null && item == checkout.Basket)
                return checkout.BasketLanding;
            if (checkout != null && item.gameObject == checkout.PurchaseBag.gameObject &&
                homeBagLanding != null && IsInside(homeBagLanding, position))
                return homeBagLanding;

            return DinnerOpening(item);
        }

        private bool IsWithinDestination(Transform destination, BoxCollider opening, Vector3 position) =>
            opening != null ? IsInside(opening, position) :
            (position - destination.position).sqrMagnitude <= placementRadius * placementRadius;

        private static bool IsInside(BoxCollider opening, Vector3 position) =>
            new Bounds(opening.center, opening.size).Contains(opening.transform.InverseTransformPoint(position));

        private bool IsAtDestination(EverydayItem item)
        {
            if (item == null)
                return false;

            BoxCollider dinner = DinnerOpening(item);
            Transform destination = dinner != null ? dinner.transform : FindTask(item)?.destination;
            return destination != null && item.RestingPlace == destination;
        }

        public bool TryRecoverItem(EverydayItem item)
        {
            if (item == null || item == taskNote || !item.gameObject.activeInHierarchy || FindTask(item) == null)
                return false;
            if (WasteDisposed && (IsWaste(item) || item.gameObject == wasteBag.gameObject))
                return false;

            if (desktopItem == item)
                desktopItem = null;

            Transform location = RecoveryTarget(item);
            if (location != null)
                item.RecoverAt(location);
            else
                item.ResetItem();

            checkout.RefreshPackingDisplay();
            UpdateProgress();
            return true;
        }

        public string RecoveryPlace(EverydayItem item)
        {
            if (item == null)
                return string.Empty;

            if (item.gameObject == checkout.PurchaseBag.gameObject)
                return "кухонный стол";
            if (checkout.IsProduct(item))
                return checkout.IsPaidItem(item) ? "полка кухни" : "полка магазина";

            return item.Kind switch
            {
                EverydayItemKind.Basket => "вход магазина",
                EverydayItemKind.Waste => "полка прихожей",
                EverydayItemKind.WasteCarton => "кухонный стол",
                EverydayItemKind.WastePaper => item == wasteItems[0] ? "стол гостиной" : "скамья прихожей",
                EverydayItemKind.Book or EverydayItemKind.Mug => "стол гостиной",
                EverydayItemKind.Letter => "почтовый ящик",
                _ => "исходное место"
            };
        }

        private Transform RecoveryTarget(EverydayItem item)
        {
            if (item.gameObject == checkout.PurchaseBag.gameObject)
                return homeBagLanding.transform;
            if (!checkout.IsPaidItem(item))
                return null;

            return item.Kind switch
            {
                EverydayItemKind.Bread => paidRecoverySpots[0],
                EverydayItemKind.Milk => paidRecoverySpots[1],
                EverydayItemKind.Apples => paidRecoverySpots[2],
                _ => null
            };
        }

        internal Transform HintTarget(out string caption, out bool placement)
        {
            placement = true;
            var rubbish = wasteBag.GetComponent<EverydayItem>();
            if (!WasteDisposed && WastePacked && (IsHolding(rubbish) || mountedContainer == rubbish) &&
                (transform.position - binOpening.transform.position).sqrMagnitude < 16f)
            {
                caption = "Отпустите пакет над баком";
                return binOpening.transform;
            }

            foreach (EverydayItem item in RecoverableItems)
            {
                if (!IsHolding(item))
                    continue;

                if (item.TryGetComponent(out CarryContainer bag) && MountHandle(bag) != null)
                {
                    caption = item.Kind == EverydayItemKind.Basket ? "Отпустите корзину" : "Отпустите пакет";
                    return bagMount;
                }

                Transform target = FindTask(item)?.destination;
                if (item == book && target != null)
                {
                    caption = "Полка";
                    return target;
                }

                if (item == mug)
                {
                    caption = "Раковина";
                    return sinkOpening.transform;
                }

                if (IsWaste(item))
                {
                    caption = "Пакет для мусора";
                    return wasteBag.transform;
                }

                if (checkout != null && item == checkout.Basket)
                {
                    caption = "Место корзины у кассы";
                    return checkout.BasketLanding.transform;
                }

                if (checkout != null && !checkout.Paid && checkout.IsProduct(item))
                {
                    bool scannerNearby = (transform.position - checkout.ScannerPosition).sqrMagnitude <= 4f;
                    if (scannerNearby && checkout.GetScannedItem(item.Kind) == null)
                    {
                        caption = "Сканер";
                        return checkout.ScannerMarker;
                    }

                    caption = "Корзина";
                    return checkout.Basket.transform;
                }

                if (checkout != null && item.gameObject == checkout.PurchaseBag.gameObject && ShoppingCompleted)
                {
                    caption = "Место пакета на столе";
                    return homeBagLanding.transform;
                }

                BoxCollider dinner = DinnerOpening(item);
                if (dinner == null)
                    continue;

                if (!ShoppingCompleted)
                {
                    caption = "Пакет для покупок";
                    return checkout.PurchaseBag.transform;
                }

                if (dinner == milkShelf && refrigeratorDoor != null && !refrigeratorDoor.IsOpen && RefrigeratorHandle != null)
                {
                    caption = "Откройте холодильник";
                    return RefrigeratorHandle;
                }

                caption = dinner == milkShelf ? "Поставьте молоко на полку" : dinner == appleBowl ? "Миска" : "Стол";
                return dinner.transform;
            }

            placement = false;
            if (!TaskNoteRead)
            {
                caption = "Список дел";
                return taskNote.transform;
            }

            switch (FirstIncompleteTask)
            {
                case DayTask.TidyHome:
                    if (!BookPlaced) { caption = "Книга"; return book.transform; }
                    if (!MugPlaced) { caption = "Кружка"; return mug.transform; }
                    caption = "Мусор";
                    EverydayItem closestWaste = null;
                    float closestDistance = float.PositiveInfinity;
                    foreach (EverydayItem item in wasteItems)
                    {
                        float distance = (item.transform.position - transform.position).sqrMagnitude;
                        if (item.Container != wasteBag && distance < closestDistance)
                        {
                            closestWaste = item;
                            closestDistance = distance;
                        }
                    }
                    return closestWaste != null ? closestWaste.transform : null;
                case DayTask.TakeOutWaste:
                    var bag = wasteBag.GetComponent<EverydayItem>();
                    if (WastePacked && (IsHolding(bag) || mountedContainer == bag))
                    {
                        caption = "Контейнер";
                        return binOpening.transform;
                    }
                    if ((transform.position - binOpening.transform.position).sqrMagnitude < 9f &&
                        (bag.transform.position - transform.position).sqrMagnitude > 25f)
                    {
                        caption = "Пакет остался дома";
                        return binOpening.transform;
                    }
                    caption = "Пакет для мусора";
                    return bag.transform;
                case DayTask.BuyGroceries:
                    if (checkout.CanPay) { caption = "Касса"; return checkout.CheckoutMarker; }
                    if (checkout.Paid) { caption = "Пакет для покупок"; return checkout.PurchaseBag.transform; }
                    caption = "Товар для покупки";
                    return checkout.FindUnscannedProduct(transform.position)?.transform;
                case DayTask.PrepareDinner:
                    caption = "Купленный продукт";
                    return checkout.GetPaidItem(!MilkPlaced ? EverydayItemKind.Milk :
                        !ApplePlaced ? EverydayItemKind.Apples : EverydayItemKind.Bread)?.transform;
                default:
                    caption = string.Empty;
                    return null;
            }
        }

        private Task FindTask(EverydayItem item) => Array.Find(tasks, task => task.item == item);

        private void Update()
        {
            if (!GameplayEnabled || wheelchair.Mode != WheelchairController.InputMode.Desktop || Keyboard.current == null)
                return;

            Keyboard keyboard = Keyboard.current;
            if (checkout != null)
                ReadDesktopCheckout(keyboard);
            if (desktopItem != null && keyboard.qKey.wasPressedThisFrame)
            {
                DropItem(desktopItem);
                desktopItem = null;
            }
            if (keyboard.fKey.wasPressedThisFrame)
                InteractDesktop();
        }

        private void ReadDesktopCheckout(Keyboard keyboard)
        {
            if (desktopItem != null && keyboard.rKey.wasPressedThisFrame &&
                CanReach(checkout.ScannerPosition, out _))
                checkout.ScanHeldProduct(desktopItem);

            bool pay = keyboard.enterKey.wasPressedThisFrame;
            int row = keyboard.digit1Key.wasPressedThisFrame ? 0 :
                keyboard.digit2Key.wasPressedThisFrame ? 1 :
                keyboard.digit3Key.wasPressedThisFrame ? 2 : -1;
            if ((!pay && row < 0) || !CanReach(checkout.ScreenPosition, out _))
                return;

            if (pay)
                checkout.Pay();
            else
                checkout.RemoveRow(row);
        }

        private void InteractDesktop()
        {
            if (desktopItem != null)
            {
                Task held = FindTask(desktopItem);
                BoxCollider opening = OpeningFor(desktopItem, desktopItem.PlacementCenter);
                if (checkout != null && desktopItem.gameObject == checkout.PurchaseBag.gameObject)
                    opening = homeBagLanding;
                Vector3 target = opening != null ? opening.transform.TransformPoint(opening.center) :
                    held != null && held.destination != null ? held.destination.position : desktopItem.transform.position;
                if ((held == null || !CanReach(target, out _) || !TryPlace(held, target)) &&
                    !TryRestDesktopContainer(desktopItem) && !TryStoreDesktopProduct(desktopItem))
                    PlaceFromHand(desktopItem);

                desktopItem = null;
                return;
            }

            float best = float.PositiveInfinity;
            foreach (Task task in tasks)
            {
                EverydayItem candidate = task.item;
                if (candidate == null || !candidate.gameObject.activeInHierarchy || candidate.isSelected)
                    continue;

                bool mounted = candidate == mountedContainer;
                Vector3 point = mounted && candidate.attachTransform != null ? candidate.attachTransform.position : candidate.PlacementCenter;
                if (!CanReach(point, out float score, candidate))
                    continue;

                // Picking a product from the shelf takes priority over reaching back to the armrest.
                if (mounted || mountedContainer != null && candidate.Container != null &&
                    candidate.Container.gameObject == mountedContainer.gameObject)
                    score += 1.15f;
                if (score < best)
                {
                    desktopItem = candidate;
                    best = score;
                }
            }

            if (!mailboxOpened && mailboxHandle != null && mailboxFlap != null && letter != null &&
                CanReach(mailboxHandle.position, out float mailDistance) && mailDistance <= best)
            {
                desktopItem = null;
                OpenMailbox();
            }
            else if (desktopItem != null)
            {
                desktopItem.TakeWithDesktopHand(desktopHand);
                NotifyPickedUp(desktopItem);
            }
        }

        private bool TryRestDesktopContainer(EverydayItem item)
        {
            if (item.Kind != EverydayItemKind.Basket ||
                !item.TryGetComponent(out CarryContainer basket) || !basket.Hangable || item.attachTransform == null)
                return false;

            if (!TryHang(item, basket, item.attachTransform))
                return false;
            gameplay.ReportInteraction(MotionEvent.ItemPlaced);
            return true;
        }

        private bool TryStoreDesktopProduct(EverydayItem item)
        {
            if (checkout == null || !checkout.IsProduct(item))
                return false;

            CarryContainer destination = null;
            Pose pose = default;
            float best = float.PositiveInfinity;
            foreach (CarryContainer container in containers)
            {
                if (container == null || !container.isActiveAndEnabled || !CanStore(container, item))
                    continue;

                var containerItem = container.GetComponent<EverydayItem>();
                bool onArmrest = mountedContainer == containerItem;
                if (!onArmrest && !CanReach(container.OpeningCenter, out _, containerItem))
                    continue;
                float distance = container == checkout.PurchaseBag ? -1f : onArmrest ? 0f :
                    (transform.position - container.OpeningCenter).sqrMagnitude;
                if (distance < best && container.TryGetPlacement(item, container.OpeningCenter, out Pose candidate, out _))
                {
                    destination = container;
                    pose = candidate;
                    best = distance;
                }
            }

            if (destination == null)
                return false;
            StoreItem(destination, item, pose);
            return true;
        }

        private bool CanReach(Vector3 position, out float score, EverydayItem target = null)
        {
            Vector3 eye = transform.position + Vector3.up * 1.12f;
            Vector3 toward = position - eye;
            float distance = toward.magnitude;
            float facing = Vector3.Dot(transform.forward, toward.normalized);
            score = distance - facing * .47f;
            return distance <= desktopReach && facing >= -.12f &&
                (!Physics.Raycast(eye, toward.normalized, out RaycastHit hit, Mathf.Max(0f, distance - .10f),
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
                (target != null && hit.collider.transform.IsChildOf(target.transform)));
        }

        private void UpdateProgress()
        {
            if (!GameplayEnabled || DayCompleted || FirstIncompleteTask.HasValue)
                return;

            DayCompleted = true;
            DayCompletedSuccessfully?.Invoke();
        }
    }
}
