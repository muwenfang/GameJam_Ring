using System.Collections.Generic;
using Ring.Abilities;
using Ring.Audio;
using Ring.Characters;
using Ring.Flow;
using Ring.Inputs;
using UnityEngine;
using UnityEngine.UI;

namespace Ring.UI
{
    /// <summary>
    /// 修订规则 1 的击杀替换面板：展示被击败者的五个能力槽（特质 / 普攻 / 本我 / 自我 / 超我），
    /// 玩家选一张替换自己的同槽位，或放弃替换恢复至满生命。面板打开期间时停并屏蔽战斗输入。
    ///
    /// 面板由 <see cref="GameFlow"/> 在 <see cref="KillRewardGate.OfferOpened"/> 时唤起，
    /// 选择结果通过 Gate 结算；关闭时恢复时间与输入。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class KillRewardPanel : MonoBehaviour
    {
        private static KillRewardPanel instance;

        private static readonly Color EmptyColor = new Color(0.16f, 0.17f, 0.20f, 1f);

        private sealed class Row
        {
            public Button Button;
            public Image Background;
            public Text Label;
            public Color BaseColor;
            public bool Selectable;
        }

        private Canvas canvas;
        private RectTransform root;
        private KillRewardGate gate;
        private KillRewardOffer offer;
        private readonly List<Row> rows = new List<Row>(AbilitySlots.Count);
        private Button confirmButton;
        private Text confirmLabel;
        private int selectedIndex = -1;
        private float previousTimeScale = 1f;
        private bool open;
        private bool suspendedInput;

        /// <summary>打开替换面板；同一时间只会有一个实例。</summary>
        public static void Open(KillRewardGate gate, KillRewardOffer offer)
        {
            if (gate == null || offer == null)
            {
                return;
            }

            if (instance == null)
            {
                var go = new GameObject("KillRewardPanel");
                instance = go.AddComponent<KillRewardPanel>();
            }

            instance.Show(gate, offer);
        }

        /// <summary>关闭面板；传入 null 表示无条件关闭，否则只关闭对应的那一项。</summary>
        public static void Close(KillRewardOffer offer)
        {
            if (instance == null)
            {
                return;
            }

            if (offer != null && instance.offer != offer)
            {
                return;
            }

            instance.Hide();
        }

        private void Show(KillRewardGate gate, KillRewardOffer offer)
        {
            if (open)
            {
                Hide();
            }

            this.gate = gate;
            this.offer = offer;
            selectedIndex = -1;

            EnsureCanvas();
            BuildUi();
            root.gameObject.SetActive(true);

            open = true;
            previousTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            if (GameInput.Instance != null)
            {
                GameInput.Instance.PushGameplaySuspension();
                suspendedInput = true;
            }

            RefreshSelection();
        }

        private void Hide()
        {
            open = false;
            offer = null;
            gate = null;

            if (root != null)
            {
                root.gameObject.SetActive(false);
            }

            if (suspendedInput && GameInput.Instance != null)
            {
                GameInput.Instance.PopGameplaySuspension();
            }

            suspendedInput = false;
            // 还原到打开前的值（可能是 0：设置面板等上层暂停仍然持有暂停权）。
            Time.timeScale = previousTimeScale;
        }

        private void OnDestroy()
        {
            if (open)
            {
                Hide();
            }

            if (instance == this)
            {
                instance = null;
            }
        }

        private void EnsureCanvas()
        {
            if (canvas != null)
            {
                return;
            }

            GameObject top = GameObject.Find("TopCanvas");
            if (top != null)
            {
                canvas = top.GetComponent<Canvas>();
                if (canvas != null && !top.activeSelf)
                {
                    top.SetActive(true);
                }
            }

            // TopCanvas 存在但场景里没有 EventSystem 时，按钮点不到 + 时停会变成死锁；
            // 这种情况改用 UiBuilder 的兜底画布（它会顺带补 EventSystem）。
            if (canvas == null || UnityEngine.EventSystems.EventSystem.current == null)
            {
                canvas = UiBuilder.CreateCanvas("KillRewardCanvas", 1000);
            }
        }

        private void BuildUi()
        {
            if (root != null)
            {
                root.gameObject.SetActive(false);
                Destroy(root.gameObject);
            }

            rows.Clear();

            root = UiBuilder.CreateFullScreenPanel(canvas.transform, "KillRewardPanel",
                new Color(0.02f, 0.03f, 0.05f, 0.90f));

            UiBuilder.CreateText(root, "Title", offer.Title, 50, UiBuilder.AccentColor,
                TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0f, 430f), new Vector2(1600f, 70f));

            UiBuilder.CreateText(root, "Subtitle", offer.Description, 26, new Color(0.85f, 0.87f, 0.9f, 1f),
                TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0f, 365f), new Vector2(1500f, 60f));

            float startY = 275f;
            const float stepY = 94f;
            for (int i = 0; i < offer.Cards.Count; i++)
            {
                KillRewardCard card = offer.Cards[i];
                int index = i;
                Button button = UiBuilder.CreateButton(root, card.Describe(),
                    new Vector2(0.5f, 0.5f), new Vector2(0f, startY - i * stepY),
                    new Vector2(980f, 82f), () => OnRowClicked(index), 30);

                var background = button.GetComponent<Image>();
                Color baseColor = card.HasCard
                    ? CharacterInstance.GetPersonaColor(card.Card.Persona, true)
                    : EmptyColor;

                button.interactable = card.Selectable;
                rows.Add(new Row
                {
                    Button = button,
                    Background = background,
                    Label = button.GetComponentInChildren<Text>(),
                    BaseColor = baseColor,
                    Selectable = card.Selectable
                });
            }

            confirmButton = UiBuilder.CreateButton(root, "确认替换",
                new Vector2(0.5f, 0.5f), new Vector2(-205f, -215f),
                new Vector2(390f, 78f), OnConfirm, 32);
            confirmLabel = confirmButton.GetComponentInChildren<Text>();

            Button healButton = UiBuilder.CreateButton(root,
                string.IsNullOrEmpty(offer.HealLabel) ? "放弃替换 · 回复至 100%" : offer.HealLabel,
                new Vector2(0.5f, 0.5f), new Vector2(230f, -215f),
                new Vector2(470f, 78f), OnHeal, 30);
            healButton.GetComponent<Image>().color = new Color(0.24f, 0.34f, 0.28f, 1f);

            UiBuilder.CreateButton(root, "追踪：" + offer.VictimName,
                new Vector2(0.5f, 0.5f), new Vector2(0f, -305f),
                new Vector2(560f, 66f), OnTrack, 26);

            UiBuilder.CreateText(root, "Hint",
                string.IsNullOrEmpty(offer.HealHint)
                    ? "时停中：五槽（含普攻）任选一张替换自己的同槽位；被夺方会从总池随机补一张。不替换则恢复至满生命。"
                    : offer.HealHint,
                22, new Color(0.65f, 0.67f, 0.7f, 1f), TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0f, -400f), new Vector2(1400f, 50f));

            // 本面板是运行时搭的，GameUiController 开局那次扫描扫不到，这里补挂点击音。
            UiClickSfx.InstallAll(root);
        }

        private void OnRowClicked(int index)
        {
            if (offer == null || !offer.SelectCard(index))
            {
                return;
            }

            selectedIndex = index;
            RefreshSelection();
        }

        private void RefreshSelection()
        {
            if (offer == null)
            {
                return;
            }

            for (int i = 0; i < rows.Count; i++)
            {
                Row row = rows[i];
                bool selected = i == selectedIndex;
                Color color = row.Selectable ? row.BaseColor : EmptyColor;
                if (selected)
                {
                    color = Color.Lerp(color, UiBuilder.AccentColor, 0.55f);
                }

                row.Background.color = color;
                row.Label.text = (selected ? "▶ " : string.Empty) + offer.Cards[i].Describe();
                row.Label.color = row.Selectable ? Color.white : new Color(0.55f, 0.56f, 0.6f, 1f);
            }

            bool canConfirm = selectedIndex >= 0
                && selectedIndex < offer.Cards.Count
                && offer.Cards[selectedIndex].Selectable;
            confirmButton.interactable = canConfirm;
            confirmLabel.text = canConfirm
                ? "确认替换：" + offer.Cards[selectedIndex].Slot.ToDisplayName()
                : "确认替换";
        }

        private void OnConfirm()
        {
            if (gate == null || selectedIndex < 0)
            {
                return;
            }

            gate.ChooseCard(selectedIndex);
        }

        private void OnHeal()
        {
            if (gate != null)
            {
                gate.ChooseHeal();
            }
        }

        private void OnTrack()
        {
            if (gate != null)
            {
                gate.ChooseB();
            }
        }
    }
}
