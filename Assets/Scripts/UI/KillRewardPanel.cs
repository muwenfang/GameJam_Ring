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
    /// 玩家选一张替换自己的同槽位，或放弃替换恢复生命，或进入「追踪」页选一个人追踪。
    /// 面板打开期间时停并屏蔽战斗输入；追踪页可以返回替换页。
    ///
    /// 面板由 <see cref="GameFlow"/> 在 <see cref="KillRewardGate.OfferOpened"/> 时唤起，
    /// 选择结果通过 Gate 结算；关闭时恢复时间与输入。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class KillRewardPanel : MonoBehaviour
    {
        private static KillRewardPanel instance;

        private static readonly Color OptionColor = new Color(0.18f, 0.20f, 0.27f, 1f);
        private static readonly Color SelectedColor = new Color(0.78f, 0.64f, 0.28f, 1f);
        private static readonly Color TrackColor = new Color(0.20f, 0.28f, 0.38f, 1f);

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
        private GameObject replaceView;
        private GameObject trackView;
        private KillRewardGate gate;
        private KillRewardOffer offer;
        private readonly List<Row> rows = new List<Row>(AbilitySlots.Count);
        private readonly List<Row> trackRows = new List<Row>(4);
        private Button confirmButton;
        private Text confirmLabel;
        private Button trackButton;
        private Button trackConfirmButton;
        private Text trackConfirmLabel;
        private int selectedIndex = -1;
        private int selectedTargetIndex = -1;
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
            selectedTargetIndex = -1;

            EnsureCanvas();
            BuildUi();
            root.gameObject.SetActive(true);
            SetTrackingView(false);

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
            trackRows.Clear();

            root = UiBuilder.CreateFullScreenPanel(canvas.transform, "KillRewardPanel",
                new Color(0.02f, 0.03f, 0.05f, 0.90f));

            BuildReplaceView();
            BuildTrackView();

            // 本面板是运行时搭的，GameUiController 开局那次扫描扫不到，这里补挂点击音。
            UiClickSfx.InstallAll(root);
        }

        private void BuildReplaceView()
        {
            replaceView = CreateView("ReplaceView");

            UiBuilder.CreateText(replaceView.transform, "Title", offer.Title, 50, UiBuilder.AccentColor,
                TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0f, 430f), new Vector2(1600f, 70f));

            Text subtitle = UiBuilder.CreateText(replaceView.transform, "Subtitle", offer.Description, 26,
                new Color(0.85f, 0.87f, 0.9f, 1f),
                TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0f, 365f), new Vector2(1500f, 60f));
            FitLabel(subtitle, 26, 16);

            float startY = 280f;
            const float stepY = 100f;
            for (int i = 0; i < offer.Cards.Count; i++)
            {
                KillRewardCard card = offer.Cards[i];
                int index = i;
                Button button = UiBuilder.CreateButton(replaceView.transform, card.Describe(),
                    new Vector2(0.5f, 0.5f), new Vector2(0f, startY - i * stepY),
                    new Vector2(1180f, 92f), () => OnRowClicked(index), 26);
                FitLabel(button.GetComponentInChildren<Text>(), 26, 12);

                var background = button.GetComponent<Image>();
                Color baseColor = OptionColor;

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

            confirmButton = UiBuilder.CreateButton(replaceView.transform, "确认替换",
                new Vector2(0.5f, 0.5f), new Vector2(-205f, -215f),
                new Vector2(390f, 78f), OnConfirm, 32);
            confirmLabel = confirmButton.GetComponentInChildren<Text>();

            Button healButton = UiBuilder.CreateButton(replaceView.transform,
                string.IsNullOrEmpty(offer.HealLabel) ? "放弃替换 · 回复至 100%" : offer.HealLabel,
                new Vector2(0.5f, 0.5f), new Vector2(230f, -215f),
                new Vector2(470f, 78f), OnHeal, 30);
            healButton.GetComponent<Image>().color = new Color(0.24f, 0.34f, 0.28f, 1f);

            trackButton = UiBuilder.CreateButton(replaceView.transform, "追踪：查看其他人的技能",
                new Vector2(0.5f, 0.5f), new Vector2(0f, -305f),
                new Vector2(640f, 66f), OnOpenTracking, 26);
            trackButton.GetComponent<Image>().color = TrackColor;
            trackButton.interactable = offer.HasTrackTarget;

            Text hint = UiBuilder.CreateText(replaceView.transform, "Hint",
                string.IsNullOrEmpty(offer.HealHint)
                    ? "时停中：特质（含普攻）/ 本我 / 自我 / 超我任选一张换到同槽位；被夺方会从总池随机补一张。不替换则恢复至满生命。"
                    : offer.HealHint,
                22, new Color(0.65f, 0.67f, 0.7f, 1f), TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0f, -400f), new Vector2(1400f, 50f));
            FitLabel(hint, 22, 14);
        }

        private void BuildTrackView()
        {
            trackView = CreateView("TrackView");

            UiBuilder.CreateText(trackView.transform, "Title", "追踪 · 选择目标", 48, UiBuilder.AccentColor,
                TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0f, 430f), new Vector2(1600f, 70f));

            Text trackSubtitle = UiBuilder.CreateText(trackView.transform, "Subtitle",
                "点击一个人查看他当前的特质与技能；确认后立刻强制一次位置钟声，并与目标交换位置。",
                25, new Color(0.85f, 0.87f, 0.9f, 1f), TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0f, 365f), new Vector2(1500f, 60f));
            FitLabel(trackSubtitle, 25, 15);

            float startY = 250f;
            const float stepY = 112f;
            for (int i = 0; i < offer.TrackTargets.Count; i++)
            {
                KillRewardTrackTarget target = offer.TrackTargets[i];
                int index = i;
                Button button = UiBuilder.CreateButton(trackView.transform, DescribeTarget(target),
                    new Vector2(0.5f, 0.5f), new Vector2(0f, startY - i * stepY),
                    new Vector2(1240f, 104f), () => OnTargetClicked(index), 20);
                FitLabel(button.GetComponentInChildren<Text>(), 20, 12);

                var background = button.GetComponent<Image>();
                Color baseColor = OptionColor;

                trackRows.Add(new Row
                {
                    Button = button,
                    Background = background,
                    Label = button.GetComponentInChildren<Text>(),
                    BaseColor = baseColor,
                    Selectable = true
                });
            }

            if (offer.TrackTargets.Count == 0)
            {
                UiBuilder.CreateText(trackView.transform, "Empty",
                    "场上暂时没有可追踪的目标（上次追踪的双方不能被再次追踪）。",
                    26, new Color(0.8f, 0.8f, 0.84f, 1f), TextAnchor.MiddleCenter,
                    new Vector2(0.5f, 0.5f), new Vector2(0f, 120f), new Vector2(1400f, 60f));
            }

            Button backButton = UiBuilder.CreateButton(trackView.transform, "← 返回替换",
                new Vector2(0.5f, 0.5f), new Vector2(-260f, -300f),
                new Vector2(360f, 66f), OnBackToReplace, 28);
            backButton.GetComponent<Image>().color = new Color(0.26f, 0.27f, 0.30f, 1f);

            trackConfirmButton = UiBuilder.CreateButton(trackView.transform, "开始追踪",
                new Vector2(0.5f, 0.5f), new Vector2(260f, -300f),
                new Vector2(420f, 66f), OnConfirmTrack, 30);
            trackConfirmButton.GetComponent<Image>().color = new Color(0.26f, 0.36f, 0.30f, 1f);
            trackConfirmLabel = trackConfirmButton.GetComponentInChildren<Text>();
            trackConfirmButton.interactable = false;

            Text trackHint = UiBuilder.CreateText(trackView.transform, "Hint",
                "追踪持续 2 次钟声，本次钟声必定触发位置交换（淘汰制下只持续 1 次）。",
                22, new Color(0.65f, 0.67f, 0.7f, 1f), TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0f, -380f), new Vector2(1400f, 50f));
            FitLabel(trackHint, 22, 14);
        }

        private GameObject CreateView(string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(root, false);
            UiBuilder.Stretch(rect);
            return go;
        }

        /// <summary>长文本在固定框内自动缩放，避免被裁切。</summary>
        private static void FitLabel(Text label, int maxSize, int minSize)
        {
            if (label == null)
            {
                return;
            }

            label.resizeTextForBestFit = true;
            label.resizeTextMaxSize = maxSize;
            label.resizeTextMinSize = minSize;
            label.verticalOverflow = VerticalWrapMode.Truncate;
        }

        private static string DescribeTarget(KillRewardTrackTarget target)
        {
            var traits = new List<string>();
            var skills = new List<string>();
            for (int i = 0; i < target.Cards.Count; i++)
            {
                AbilityCard card = target.Cards[i];
                if (!card.IsValid)
                {
                    continue;
                }

                if (card.Slot == AbilitySlot.Trait)
                {
                    traits.Add(card.ToDisplayName());
                }
                else
                {
                    skills.Add(card.ToDisplayName());
                }
            }

            string traitText = traits.Count > 0 ? string.Join("、", traits) : "无";
            string skillText = skills.Count > 0 ? string.Join("、", skills) : "无";
            return target.Name + "\n特质：" + traitText + "\n技能：" + skillText;
        }

        private void SetTrackingView(bool tracking)
        {
            if (replaceView != null)
            {
                replaceView.SetActive(!tracking);
            }

            if (trackView != null)
            {
                trackView.SetActive(tracking);
            }
        }

        private void OnOpenTracking()
        {
            if (offer == null || !offer.HasTrackTarget)
            {
                return;
            }

            selectedTargetIndex = offer.TrackTargets.Count > 0 ? 0 : -1;
            RefreshTrackSelection();
            SetTrackingView(true);
        }

        private void OnBackToReplace()
        {
            SetTrackingView(false);
        }

        private void OnTargetClicked(int index)
        {
            if (offer == null || index < 0 || index >= offer.TrackTargets.Count)
            {
                return;
            }

            if (index == selectedTargetIndex)
            {
                selectedTargetIndex = -1;
                RefreshTrackSelection();
                return;
            }

            selectedTargetIndex = index;
            RefreshTrackSelection();
        }

        private void RefreshTrackSelection()
        {
            if (offer == null)
            {
                return;
            }

            for (int i = 0; i < trackRows.Count; i++)
            {
                Row row = trackRows[i];
                bool selected = i == selectedTargetIndex;
                Color color = selected ? SelectedColor : OptionColor;

                row.Background.color = color;
                row.Label.text = (selected ? "▶ " : string.Empty) + DescribeTarget(offer.TrackTargets[i]);
            }

            bool canTrack = selectedTargetIndex >= 0 && selectedTargetIndex < offer.TrackTargets.Count;
            if (trackConfirmButton != null)
            {
                trackConfirmButton.interactable = canTrack;
            }

            if (trackConfirmLabel != null)
            {
                trackConfirmLabel.text = canTrack
                    ? "开始追踪：" + offer.TrackTargets[selectedTargetIndex].Name
                    : "开始追踪";
            }
        }

        private void OnConfirmTrack()
        {
            if (gate == null || offer == null || selectedTargetIndex < 0
                || selectedTargetIndex >= offer.TrackTargets.Count)
            {
                return;
            }

            gate.ChooseTrack(offer.TrackTargets[selectedTargetIndex].Id);
        }

        private void OnRowClicked(int index)
        {
            if (offer == null)
            {
                return;
            }

            // 再次点击已选中的那一行 = 取消选中，颜色回到未选状态。
            if (index == selectedIndex)
            {
                selectedIndex = -1;
                RefreshSelection();
                return;
            }

            if (!offer.SelectCard(index))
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
                Color color = selected ? SelectedColor : OptionColor;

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
    }
}
