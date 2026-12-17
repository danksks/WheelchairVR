using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace WheelchairVR
{
    [DisallowMultipleComponent]
    public sealed class GroceryCheckout : MonoBehaviour
    {
        private const int ProductKinds = 3;

        [SerializeField] private EverydayRoute route;
        [SerializeField] private EverydayItem[] products;
        [SerializeField] private EverydayItem basket;
        [SerializeField] private BoxCollider basketLanding;
        [SerializeField] private CarryContainer purchaseBag;
        [SerializeField] private BoxCollider scanner;
        [SerializeField] private TMP_Text receiptDisplay;
        [SerializeField] private TMP_Text[] receiptRows;
        [SerializeField] private TMP_Text statusDisplay;
        [SerializeField] private TMP_Text paymentLabel;
        [SerializeField] private TMP_Text[] removeLabels;
        [SerializeField] private XRSimpleInteractable paymentButton;
        [SerializeField] private XRSimpleInteractable[] removeButtons;

        private readonly EverydayItem[] receipt = new EverydayItem[ProductKinds];
        private readonly HashSet<EverydayItem> overScanner = new();

        public EverydayItem Basket => basket;
        public BoxCollider BasketLanding => basketLanding;
        public CarryContainer PurchaseBag => purchaseBag;
        internal Transform ScannerMarker => scanner.transform;
        internal Transform CheckoutMarker => receiptDisplay.transform;
        public Vector3 ScannerPosition => scanner.transform.TransformPoint(scanner.center);
        public Vector3 ScreenPosition => receiptDisplay.transform.position;
        public bool CanPay => !Paid && CompleteReceipt;
        public bool Paid { get; private set; }
        public bool BagCollected { get; private set; }
        public bool BreadScanned => receipt[0] != null;
        public bool MilkScanned => receipt[1] != null;
        public bool AppleScanned => receipt[2] != null;
        public bool BreadPacked => IsPacked(0);
        public bool MilkPacked => IsPacked(1);
        public bool ApplePacked => IsPacked(2);
        public bool PurchasesPacked => BreadPacked && MilkPacked && ApplePacked;

        private bool CompleteReceipt => BreadScanned && MilkScanned && AppleScanned;

        private void Update()
        {
            if (!route.GameplayEnabled || Paid)
                return;

            var opening = new Bounds(scanner.center, scanner.size);
            foreach (EverydayItem product in products)
            {
                bool scanning = route.IsHolding(product) &&
                    opening.Contains(scanner.transform.InverseTransformPoint(product.PlacementCenter));
                if (!scanning)
                    overScanner.Remove(product);
                else if (overScanner.Add(product))
                    ScanHeldProduct(product);
            }
        }

        internal bool ScanHeldProduct(EverydayItem item)
        {
            if (!route.GameplayEnabled || Paid || item == null || !route.IsHolding(item) || Array.IndexOf(products, item) < 0)
                return false;

            int row = ProductRow(item.Kind);
            if (row < 0)
                return false;
            if (receipt[row] != null)
            {
                UpdateScreen(receipt[row] == item ? "Товар уже в чеке" : "Позиция уже в чеке");
                return false;
            }

            receipt[row] = item;
            route.NotifyProductScanned(item);
            UpdateScreen(CanPay ? "Можно оплатить" : "Поднесите товар к сканеру");
            return true;
        }

        public void RemoveRow(int row)
        {
            if (!route.GameplayEnabled || Paid || row < 0 || row >= receipt.Length || receipt[row] == null)
                return;

            receipt[row] = null;
            UpdateScreen("Позиция удалена");
        }

        public void Pay()
        {
            if (!route.GameplayEnabled || !CanPay)
                return;

            Paid = true;
            overScanner.Clear();
            purchaseBag.gameObject.SetActive(true);
            RefreshPackingDisplay();
            route.NotifyCheckoutPaid();
        }

        public EverydayItem GetPaidItem(EverydayItemKind kind)
        {
            int row = ProductRow(kind);
            return Paid && row >= 0 ? receipt[row] : null;
        }

        public EverydayItem GetScannedItem(EverydayItemKind kind)
        {
            int row = ProductRow(kind);
            return row >= 0 ? receipt[row] : null;
        }

        internal EverydayItem FindUnscannedProduct(Vector3 position)
        {
            EverydayItem nearest = null;
            float best = float.PositiveInfinity;
            foreach (EverydayItem item in products)
            {
                if (GetScannedItem(item.Kind) != null)
                    continue;

                float distance = (item.transform.position - position).sqrMagnitude;
                if (distance < best)
                {
                    nearest = item;
                    best = distance;
                }
            }

            return nearest;
        }

        internal bool IsProduct(EverydayItem item) => Array.IndexOf(products, item) >= 0;

        internal bool IsPaidItem(EverydayItem item) => item != null && GetPaidItem(item.Kind) == item;

        internal void NotifyPickedUp(EverydayItem item)
        {
            if (Paid && item.gameObject == purchaseBag.gameObject && PurchasesPacked)
                BagCollected = true;

            RefreshPackingDisplay();
        }

        internal void RefreshPackingDisplay()
        {
            if (Paid)
                UpdateScreen(BagCollected ? "Покупки получены" :
                    PurchasesPacked ? "Заберите пакет" : "Сложите покупки в пакет");
        }

        internal void ResetCheckout()
        {
            Array.Clear(receipt, 0, receipt.Length);
            overScanner.Clear();
            Paid = BagCollected = false;
            purchaseBag.gameObject.SetActive(false);
            UpdateScreen("Поднесите товар к сканеру");
        }

        private bool IsPacked(int row) => Paid && receipt[row] != null && receipt[row].Container == purchaseBag;

        private void UpdateScreen(string message)
        {
            receiptRows[0].text = ReceiptLine(0, "Хлеб");
            receiptRows[1].text = ReceiptLine(1, "Молоко");
            receiptRows[2].text = ReceiptLine(2, "Яблоко");
            statusDisplay.text = message;
            paymentButton.enabled = CanPay;
            paymentLabel.color = CanPay ? Color.white : Color.gray;

            for (int i = 0; i < receipt.Length; i++)
            {
                bool removable = !Paid && receipt[i] != null;
                removeButtons[i].enabled = removable;
                removeLabels[i].color = removable ? Color.white : Color.gray;
            }
        }

        private string ReceiptLine(int row, string label) =>
            label + (receipt[row] == null ? "  —" : IsPacked(row) ? "  в пакете" : Paid ? "  оплачен" : "  1 шт.");

        private static int ProductRow(EverydayItemKind kind) => kind switch
        {
            EverydayItemKind.Bread => 0,
            EverydayItemKind.Milk => 1,
            EverydayItemKind.Apples => 2,
            _ => -1
        };
    }
}
