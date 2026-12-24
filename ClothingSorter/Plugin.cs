using System;
using System.Collections.Generic;
using HarmonyLib;
using MelonLoader;
using UnityEngine;
using UnityEngine.UI;

using InventoryManager = Il2CppSunshine.InventoryManager;
using InventoryItem = Il2CppSunshine.Metric.InventoryItem;
using Skill = Il2CppSunshine.Metric.Skill;
using AbilityType = Il2CppSunshine.Metric.AbilityType;
using SkillType = Il2CppSunshine.Metric.SkillType;
using InventoryItemList = Il2Cpp.InventoryItemList;
using ItemTabGroup = Il2Cpp.ItemTabGroup;
using InventoryTabPanel = Il2Cpp.InventoryTabPanel;
using InventoryTabButton = Il2Cpp.InventoryTabButton;
using UIDraggable = Il2CppSunshine.UIDraggable;

[assembly: MelonInfo(typeof(ClothingSorter.ClothingSorterMod), "Clothing Sorter", "1.0.0", "doubao")]
[assembly: MelonGame(null, null)]

namespace ClothingSorter
{
    public enum SortMode
    {
        Off = 0,
        Total = 1,
        INT = 2,
        PSY = 3,
        FYS = 4,
        MOT = 5,
    }

    public class ClothingSorterMod : MelonMod
    {
        internal static readonly string[] Labels = { "默认顺序", "总加成", "智力", "心理", "体格", "敏捷" };

        // 每个属性的 6 个子技能，按游戏角色面板顺序；索引与 SortMode 对齐（0/1 无子项）
        internal static readonly int[][] SkillTable =
        {
            null,
            null,
            new[] { 1, 2, 3, 4, 5, 6 },        // 智力
            new[] { 7, 8, 9, 10, 12, 11 },     // 心理：意志/内陆帝国/共情/权威/精神交流/暗示
            new[] { 15, 18, 13, 14, 17, 19 },  // 体格：耐力/疼痛耐受/物理仪器/电气化学/半明半暗/颤栗
            new[] { 20, 21, 26, 27, 28, 29 },  // 敏捷：手眼协调/感知/反应速度/机敏/交涉/沉着
        };

        static readonly string[][] SkillNamesFallback =
        {
            null,
            null,
            new[] { "逻辑", "博学多闻", "修辞", "戏剧", "概念化", "视觉计算" },
            new[] { "意志", "内陆帝国", "共情", "权威", "精神交流", "暗示" },
            new[] { "耐力", "疼痛耐受", "物理仪器", "电气化学", "半明半暗", "颤栗" },
            new[] { "手眼协调", "感知", "反应速度", "机敏", "交涉", "沉着" },
        };

        internal static readonly int[] SelSkill = { -1, -1, -1, -1, -1, -1 };   // 每个属性已选子技能，-1=全系

        const float RowY = -40f;      // centre line of the row right under the tab strip
        const float BarW = 565f;      // overlay bar size in canvas units
        const float BarH = 26f;
        const float BarX = 4f;        // overlay bar position, from the top-left of the screen
        const float BarY = 142f;
        const float BtnW = 72f;
        const float StepX = 76f;
        const float GapAboveGrid = 26f;

        internal static SortMode Mode = SortMode.Off;

        static MelonPreferences_Entry<int> prefMode;
        static MelonPreferences_Entry<bool> prefDebugBar;
        static MelonPreferences_Entry<int> prefOffsetY;
        static MelonPreferences_Entry<int> prefBarX;
        static MelonPreferences_Entry<bool> prefOpenClothes;
        static readonly MelonPreferences_Entry<int>[] prefSkill = new MelonPreferences_Entry<int>[6];
        static RectTransform ovDrop;
        static readonly List<InventoryTabButton> dropRows = new List<InventoryTabButton>();
        static int dropFor = -1;            // 展开下拉的属性索引(2..5)，-1=收起
        static bool droppedOnce;
        static bool prevBarVisible;
        static InventoryTabButton btnTemplate;        static bool openedClothes;
        static readonly List<InventoryTabButton> barButtons = new List<InventoryTabButton>();
        // 展开态底板：放在 ovBar 这一层（克隆按钮里没有底图，塞进按钮会被别的东西盖掉）
        static UnityEngine.UI.Image openPlate;
        static RectTransform openPlateRt;
        static Transform barRoot;
        static bool barBuilt;
        static float nextBarTry;
        static float nextSortTry;
        static int stableHits;
        static bool loggedOnce;
        static bool posLogged;

        internal static Il2Cpp.TabbedSlotData<ItemTabGroup, InventoryItem, InventoryItemList> lastData;

        public override void OnInitializeMelon()
        {
            var cat = MelonPreferences.CreateCategory("ClothingSorter", "服装排序器");
            prefMode = cat.CreateEntry("Mode", 0, "排序模式", "0=默认 1=总加成 2=智力 3=心理 4=体格 5=敏捷");
            prefDebugBar = cat.CreateEntry("DebugShowBar", false, "始终显示排序栏（调试）", "在非服装页也显示排序栏，用于核对位置");
            prefOffsetY = cat.CreateEntry("BarOffsetY", 0, "排序栏纵向微调", "正数向下，负数向上");
            prefBarX = cat.CreateEntry("BarOffsetX", 0, "排序栏横向微调", "正数向右，负数向左");
            prefOpenClothes = cat.CreateEntry("DebugOpenClothes", false, "启动后自动切到服装页（调试）", "进入背包时自动激活服装页签");
            prefSkill[2] = cat.CreateEntry("SkillINT", -1, "智力子技能", "-1=全系，0..5 对应角色面板顺序");
            prefSkill[3] = cat.CreateEntry("SkillPSY", -1, "心理子技能", "-1=全系，0..5 对应角色面板顺序");
            prefSkill[4] = cat.CreateEntry("SkillFYS", -1, "体格子技能", "-1=全系，0..5 对应角色面板顺序");
            prefSkill[5] = cat.CreateEntry("SkillMOT", -1, "敏捷子技能", "-1=全系，0..5 对应角色面板顺序");
            for (int i = 2; i <= 5; i++)
            {
                int v = prefSkill[i] != null ? prefSkill[i].Value : -1;
                SelSkill[i] = (v >= 0 && v < 6) ? v : -1;
            }
            Mode = (SortMode)Math.Clamp(prefMode.Value, 0, 5);

            try
            {
                HarmonyInstance.PatchAll(typeof(SortTabPatch));
                LoggerInstance.Msg("[ClothingSorter] Harmony patch ok, mode=" + Mode);
            }
            catch (Exception e)
            {
                LoggerInstance.Error("[ClothingSorter] Harmony patch failed: " + e);
            }
        }

        public override void OnUpdate()
        {
            float now = Time.unscaledTime;

            if (!barBuilt && now > nextBarTry)
            {
                nextBarTry = now + 1f;
                TryBuildBar();
            }

            UpdateBarVisibility();
            UpdateButtonStates();
            DumpOnce();

            if (!openedClothes && prefOpenClothes != null && prefOpenClothes.Value)
            {
                var p = InventoryTabPanel.Singleton;
                if (p != null && p.gameObject.activeInHierarchy && p.transform.position.y < 4000f)
                {
                    openedClothes = true;
                    try
                    {
                        var dict = p.inventoryTabButtons;
                        if (dict != null && dict.ContainsKey(ItemTabGroup.CLOTHES))
                        {
                            var tabBtn = dict[ItemTabGroup.CLOTHES];
                            if (tabBtn != null && tabBtn.TabButton != null) tabBtn.TabButton.onClick.Invoke();
                        }
                    }
                    catch (Exception e) { MelonLogger.Warning("[CS] activate failed: " + e.Message); }
                }
            }

            if (Input.GetKeyDown(KeyCode.F6))
                OnModePicked(((int)Mode + 1) % Labels.Length);

            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1))
            {
                if (dropFor >= 0) { dropFor = -1; UpdateDrop(); }
            }
            if (ovRoot != null)
            {
                bool vis = ovRoot.activeSelf;
                if (prevBarVisible && !vis && dropFor >= 0) { dropFor = -1; UpdateDrop(); }
                prevBarVisible = vis;
            }

            if (Mode != SortMode.Off && now > nextSortTry)
            {
                nextSortTry = now + 0.4f;
                if (IsClothesTabVisible())
                    TrySort();
            }
        }

        static bool IsClothesTabVisible()
        {
            var panel = InventoryTabPanel.Singleton;
            return panel != null
                   && panel.gameObject.activeInHierarchy
                   && (int)panel.CurrentItemTabGroup == (int)ItemTabGroup.CLOTHES;
        }

        // ---------------- UI ----------------

        static GameObject ovRoot;
        static RectTransform ovBar;

        static void EnsureOverlay()
        {
            if (ovRoot != null) return;
            ovRoot = new GameObject("ClothingSorterOverlay");
            UnityEngine.Object.DontDestroyOnLoad(ovRoot);
            var cv = ovRoot.AddComponent<UnityEngine.Canvas>();
            cv.renderMode = UnityEngine.RenderMode.ScreenSpaceOverlay;
            cv.sortingOrder = 8000;
            var sc = ovRoot.AddComponent<UnityEngine.UI.CanvasScaler>();
            sc.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ConstantPixelSize;
            sc.scaleFactor = Screen.width / 2560f;
            var gr = ovRoot.AddComponent<UnityEngine.UI.GraphicRaycaster>();
            gr.enabled = true;

            var bar = new GameObject("sortbar");
            bar.transform.SetParent(ovRoot.transform, false);
            ovBar = bar.AddComponent<RectTransform>();
            ovBar.anchorMin = new Vector2(0f, 1f);
            ovBar.anchorMax = new Vector2(0f, 1f);
            ovBar.pivot = new Vector2(0f, 1f);
            ovBar.sizeDelta = new Vector2(BarW, BarH);
            ovBar.anchoredPosition = new Vector2(BarX, -BarY);

            var bg = new GameObject("bg");
            bg.transform.SetParent(ovBar, false);
            var bimg = bg.AddComponent<UnityEngine.UI.Image>();
            bimg.color = new Color(0.92f, 0.91f, 0.88f, 0.97f);
            bimg.raycastTarget = false;
            var brt = bg.GetComponent<RectTransform>();
            brt.anchorMin = Vector2.zero;
            brt.anchorMax = Vector2.one;
            brt.offsetMin = Vector2.zero;
            brt.offsetMax = Vector2.zero;
            MelonLogger.Msg("[ClothingSorter] overlay canvas ready, screen=" + Screen.width + "x" + Screen.height);
        }

        static void TryBuildBar()
        {
            if (barBuilt) return;
            var panel = InventoryTabPanel.Singleton;
            if (panel == null) return;

            var tmpl = panel.tabButtonTemplate;
            if (tmpl == null) return;
            btnTemplate = tmpl;

            try
            {
                EnsureOverlay();
                var parent = ovBar;
                barButtons.Clear();
                for (int i = 0; i < Labels.Length; i++)
                {
                    var clone = UnityEngine.Object.Instantiate(tmpl, parent);
                    clone.gameObject.name = "ClothingSorter_" + Labels[i];

                    foreach (var mb in clone.GetComponentsInChildren<MonoBehaviour>(true))
                    {
                        if (mb == null) continue;
                        if (mb.GetType().Name == "Localize") mb.enabled = false;
                    }

                    var btn = clone.TabButton;
                    if (btn != null)
                    {
                        btn.onClick.RemoveAllListeners();
                        int idx = i;
                        System.Action cb = idx >= 2 ? (System.Action)(() => OnAbilityClicked(idx))
                                                    : (System.Action)(() => OnModePicked(idx));
                        btn.onClick.AddListener(cb);
                    }

                    if (clone.ButtonText != null)
                    {
                        clone.ButtonText.text = Labels[i];
                        try
                        {
                            clone.ButtonText.enableAutoSizing = true;
                            clone.ButtonText.fontSizeMin = 9f;
                            clone.ButtonText.fontSizeMax = 20f;
                        }
                        catch { }
                    }
                    if (clone.Notifier != null) clone.Notifier.gameObject.SetActive(false);
                    if (clone.Separator != null) clone.Separator.gameObject.SetActive(false);
                    var rt = clone.transform.TryCast<RectTransform>();
                    if (rt != null)
                    {
                        rt.anchorMin = new Vector2(0f, 1f);
                        rt.anchorMax = new Vector2(0f, 1f);
                        rt.pivot = new Vector2(0f, 1f);
                        rt.sizeDelta = new Vector2(BarW / Labels.Length - 2f, BarH);
                        rt.anchoredPosition = new Vector2(i * (BarW / Labels.Length), 0f);
                        rt.localScale = Vector3.one;
                    }

                    try { clone.Enable(); } catch { }
                    DressButton(clone, true);

                    // 展开态底板统一在 ovBar 层做，这里不用给按钮加任何东西


                    if (prefDebugBar != null && prefDebugBar.Value)
                    {
                        var dgo = new GameObject("dbgfill");
                        dgo.transform.SetParent(clone.transform, false);
                        dgo.transform.SetAsFirstSibling();
                        var img = dgo.AddComponent<UnityEngine.UI.Image>();
                        img.color = new Color(1f, 0f, 0f, 0.6f);
                        img.raycastTarget = false;
                        var drt = dgo.GetComponent<RectTransform>();
                        drt.anchorMin = Vector2.zero;
                        drt.anchorMax = Vector2.one;
                        drt.offsetMin = Vector2.zero;
                        drt.offsetMax = Vector2.zero;
                    }

                    // defeat any fade-out state the vanilla button component may apply
                    try
                    {
                        var cg = clone.GetComponent<CanvasGroup>();
                        if (cg != null) { cg.alpha = 1f; cg.blocksRaycasts = true; }
                    }
                    catch (Exception e) { MelonLogger.Warning("[ClothingSorter] clone prep failed: " + e.Message); }

                    clone.gameObject.SetActive(false);
                    barButtons.Add(clone);
                }

                barBuilt = true;
                BuildDrop();
                BuildPlate();
                PlaceBar();
                UpdateButtonStates();
                MelonLogger.Msg("[ClothingSorter] sort bar built");
                DumpLayout(parent);
            }
            catch (Exception e)
            {
                MelonLogger.Error("[ClothingSorter] build bar failed: " + e);
            }
        }

        // align the row to the top-left corner of the item grid (vertical step scroll view)
        static bool dumped;

        // ---------------- 子技能下拉菜单 ----------------

        // 统一整理一个克隆来的页签按钮：铺满父格、文字不撑框、关掉残留装饰
        static void DressButton(InventoryTabButton b, bool center)
        {
            if (b == null) return;
            try
            {
                foreach (var mb in b.GetComponentsInChildren<Behaviour>(true))
                {
                    if (mb == null) continue;
                    var n = mb.GetType().Name;
                    if (n.Contains("ContentSizeFitter") || n.Contains("LayoutGroup") || n == "Localize")
                        mb.enabled = false;
                }
            }
            catch { }

            var tb = b.TabButton != null ? b.TabButton.transform.TryCast<RectTransform>() : null;
            if (tb != null)
            {
                tb.anchorMin = Vector2.zero; tb.anchorMax = Vector2.one;
                tb.offsetMin = Vector2.zero; tb.offsetMax = Vector2.zero;
                tb.localScale = Vector3.one;
            }
            if (b.ButtonText != null)
            {
                var t = b.ButtonText.transform.TryCast<RectTransform>();
                if (t != null)
                {
                    t.anchorMin = Vector2.zero; t.anchorMax = Vector2.one;
                    t.offsetMin = new Vector2(center ? 2f : 9f, 0f);
                    t.offsetMax = new Vector2(center ? -2f : -6f, 0f);
                    t.localScale = Vector3.one;
                }
                b.ButtonText.alignment = center ? Il2CppTMPro.TextAlignmentOptions.Center
                                                 : Il2CppTMPro.TextAlignmentOptions.Left;
                b.ButtonText.enableAutoSizing = true;
                b.ButtonText.fontSizeMin = 8f;
                b.ButtonText.fontSizeMax = 20f;
                if (b.Separator != null) b.Separator.gameObject.SetActive(false);
                if (b.Notifier != null) b.Notifier.gameObject.SetActive(false);
            }
            KillDecor(b.transform);
        }

        // 关掉克隆里会自己复活的小装饰（选择竖线 / 分隔符 / 通知点）
        static void KillDecor(Transform t)
        {
            if (t == null) return;
            for (int k = 0; k < t.childCount; k++)
            {
                var ch = t.GetChild(k);
                if (ch == null) continue;
                var nm = ch.name;
                if (nm.Contains("SelectionMarker") || nm.Contains("Separator") || nm.Contains("Notifier") || nm.Contains("dbgfill"))
                {
                    if (ch.gameObject.activeSelf) ch.gameObject.SetActive(false);
                    continue;
                }
                KillDecor(ch);
            }
        }

        const float DropW = 190f;

        static string SkillName(int ability, int idx)
        {
            if (ability < 2 || ability > 5 || idx < 0 || idx > 5) return "";
            int st = SkillTable[ability][idx];
            try
            {
                var s = Skill.SkillTypeToLocalizedName((SkillType)st, false);
                if (!string.IsNullOrEmpty(s)) return s;
            }
            catch { }
            return SkillNamesFallback[ability][idx];
        }

        // 属性按钮上显示的文字：选了子技能就显示子技能名
        static string LabelFor(int i)
        {
            if (i >= 2 && i <= 5 && SelSkill[i] >= 0) return SkillName(i, SelSkill[i]);
            return Labels[i];
        }

        static void BuildDrop()
        {
            if (ovRoot == null || ovBar == null || btnTemplate == null || ovDrop != null) return;
            var go = new GameObject("dropdown");
            go.transform.SetParent(ovBar.transform, false);   // 挂在排序栏下，坐标可靠
            ovDrop = go.AddComponent<RectTransform>();
            ovDrop.anchorMin = new Vector2(0f, 0f);
            ovDrop.anchorMax = new Vector2(0f, 0f);
            ovDrop.pivot = new Vector2(0f, 1f);
            ovDrop.sizeDelta = new Vector2(DropW, BarH * 7f + 4f);
            ovDrop.anchoredPosition = new Vector2(0f, -(BarH + 2f));

            var bg = new GameObject("bg");
            bg.transform.SetParent(ovDrop, false);
            var bimg = bg.AddComponent<UnityEngine.UI.Image>();
            bimg.color = new Color(0.92f, 0.91f, 0.88f, 1f);
            bimg.raycastTarget = false;
            var brt = bg.GetComponent<RectTransform>();
            brt.anchorMin = Vector2.zero;
            brt.anchorMax = Vector2.one;
            brt.offsetMin = Vector2.zero;
            brt.offsetMax = Vector2.zero;

            for (int r = 0; r < 7; r++)
            {
                var row = UnityEngine.Object.Instantiate(btnTemplate, ovDrop);
                row.gameObject.name = "ClothingSorter_row" + r;
                foreach (var mb in row.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (mb == null) continue;
                    if (mb.GetType().Name == "Localize") mb.enabled = false;
                }
                if (row.TabButton != null)
                {
                    row.TabButton.onClick.RemoveAllListeners();
                    int rr = r;
                    System.Action cb = () => OnSkillPicked(rr);
                    row.TabButton.onClick.AddListener(cb);
                }
                if (row.ButtonText != null)
                {
                    row.ButtonText.enableAutoSizing = true;
                    row.ButtonText.fontSizeMin = 9f;
                    row.ButtonText.fontSizeMax = 20f;
                }
                if (row.Notifier != null) row.Notifier.gameObject.SetActive(false);
                if (row.Separator != null) row.Separator.gameObject.SetActive(false);

                row.gameObject.SetActive(true);                       // template is inactive -> must re-activate
                if (row.TabButton != null) { row.TabButton.enabled = true; row.TabButton.interactable = true; }
                if (row.ButtonText != null)
                {
                    row.ButtonText.gameObject.SetActive(true);
                    row.ButtonText.enabled = true;
                }

                var rt = row.transform.TryCast<RectTransform>();
                if (rt != null)
                {
                    rt.anchorMin = new Vector2(0f, 1f);
                    rt.anchorMax = new Vector2(0f, 1f);
                    rt.pivot = new Vector2(0f, 1f);
                    rt.sizeDelta = new Vector2(DropW - 4f, BarH);
                    rt.anchoredPosition = new Vector2(2f, -2f - r * BarH);
                    rt.localScale = Vector3.one;
                }
                try { row.Enable(); } catch { }
                DressButton(row, false);
                try
                {
                    var cg = row.GetComponent<CanvasGroup>();
                    if (cg != null) { cg.alpha = 1f; cg.blocksRaycasts = true; }
                }
                catch { }
                dropRows.Add(row);
            }
            go.SetActive(false);
            MelonLogger.Msg("[ClothingSorter] dropdown built, rows=" + dropRows.Count);
        }

        internal static void OnAbilityClicked(int ability)
        {
            if (ability < 2 || ability > 5) return;
            if ((int)Mode == ability && dropFor == ability) { dropFor = -1; return; }   // 再点一次收起
            bool sameAbility = (int)Mode == ability;
            Mode = (SortMode)ability;
            if (prefMode != null) prefMode.Value = ability;
            try { MelonPreferences.Save(); } catch { }   // 立刻落盘，避免强退时丢失
            dropFor = ability;
            UpdateButtonStates();
            if (!sameAbility) Resort(SelSkill[ability] >= 0 ? SkillName(ability, SelSkill[ability]) : Labels[ability]);
        }

        internal static void OnSkillPicked(int row)
        {
            if (dropFor < 2 || dropFor > 5) return;
            int ability = dropFor;
            SelSkill[ability] = row == 0 ? -1 : row - 1;
            if (prefSkill[ability] != null) prefSkill[ability].Value = SelSkill[ability];
            try { MelonPreferences.Save(); } catch { }
            dropFor = -1;
            Mode = (SortMode)ability;
            if (prefMode != null) prefMode.Value = ability;
            UpdateButtonStates();
            Resort(SelSkill[ability] >= 0 ? SkillName(ability, SelSkill[ability]) : Labels[ability] + "/全系");
        }

        static void DumpOnce()
        {
            if (dumped) return;
            if (prefDebugBar == null || !prefDebugBar.Value) { dumped = true; return; }   // diagnostics only in debug mode
            var panel = InventoryTabPanel.Singleton;
            if (panel == null) return;
            if (!panel.gameObject.activeInHierarchy) return;
            if (panel.transform.position.y > 4000f) return;   // panel parked off-screen = closed
            if (!IsClothesTabVisible() && panel.CurrentItemTabGroup == ItemTabGroup.CLOTHES) return;
            dumped = true;

            try
            {
                MelonLogger.Msg("[CS] SCREEN=" + Screen.width + "x" + Screen.height);
                var prt0 = panel.tabButtonParent.TryCast<RectTransform>();
                if (prt0 != null)
                {
                    for (int i = 0; i < prt0.childCount; i++)
                    {
                        var c = prt0.GetChild(i);
                        var rt = c.TryCast<RectTransform>();
                        if (rt == null) continue;
                        var bl = rt.TransformPoint(new Vector3(-rt.rect.width * rt.pivot.x, -rt.rect.height * rt.pivot.y, 0f));
                        var tr = rt.TransformPoint(new Vector3(rt.rect.width * (1f - rt.pivot.x), rt.rect.height * (1f - rt.pivot.y), 0f));
                        var s0 = RectTransformUtility.WorldToScreenPoint(null, bl);
                        var s1 = RectTransformUtility.WorldToScreenPoint(null, tr);
                        MelonLogger.Msg("[CS] SCR " + c.name + " " + s0.x.ToString("F0") + "," + s0.y.ToString("F0") +
                                        " -> " + s1.x.ToString("F0") + "," + s1.y.ToString("F0"));
                        MelonLogger.Msg("[CS] LOC " + c.name +
                                        " a=" + rt.anchorMin.x.ToString("F2") + "," + rt.anchorMin.y.ToString("F2") +
                                        "/" + rt.anchorMax.x.ToString("F2") + "," + rt.anchorMax.y.ToString("F2") +
                                        " p=" + rt.pivot.x.ToString("F2") + "," + rt.pivot.y.ToString("F2") +
                                        " pos=" + rt.anchoredPosition.x.ToString("F1") + "," + rt.anchoredPosition.y.ToString("F1") +
                                        " sd=" + rt.sizeDelta.x.ToString("F1") + "x" + rt.sizeDelta.y.ToString("F1") +
                                        " sc=" + rt.localScale.x.ToString("F2"));
                    }
                }

                var t = panel.transform;
                for (int d = 0; d < 8 && t != null; d++)
                {
                    var rt = t.TryCast<RectTransform>();
                    MelonLogger.Msg("[CS] UP" + d + " " + t.name +
                                    (rt != null ? " w=" + rt.position.x.ToString("F0") + "," + rt.position.y.ToString("F0") +
                                                  " s=" + rt.rect.width.ToString("F0") + "x" + rt.rect.height.ToString("F0") +
                                                  " sc=" + rt.lossyScale.x.ToString("F2") : ""));
                    t = t.parent;
                }

                var sv = panel.verticalStepScrollView;
                if (sv != null)
                {
                    var sr = sv.transform.TryCast<RectTransform>();
                    MelonLogger.Msg("[CS] sv name=" + sv.gameObject.name +
                                    (sr != null ? " w=" + sr.position.x.ToString("F0") + "," + sr.position.y.ToString("F0") +
                                                  " s=" + sr.rect.width.ToString("F0") + "x" + sr.rect.height.ToString("F0") : ""));
                }

                var mgr = InventoryManager.Singleton;
                if (mgr != null) DumpTree(mgr.transform, 0, 0);
            }
            catch (Exception e) { MelonLogger.Error("[CS] dump failed: " + e.Message); }
        }

        static int dumpLines;

        static void DumpTree(Transform t, int depth, int idx)
        {
            if (t == null || dumpLines > 400) return;
            var rt = t.TryCast<RectTransform>();
            MelonLogger.Msg("[CS] " + new string(' ', depth * 2) + (idx) + " " + t.name +
                            " act=" + t.gameObject.activeInHierarchy +
                            (rt != null ? " w=" + rt.position.x.ToString("F0") + "," + rt.position.y.ToString("F0") +
                                          " s=" + rt.rect.width.ToString("F0") + "x" + rt.rect.height.ToString("F0") : ""));
            dumpLines++;
            if (depth >= 4) return;
            for (int i = 0; i < t.childCount && dumpLines <= 400; i++)
                DumpTree(t.GetChild(i), depth + 1, i);
        }

        static void DumpDesc(Transform t, int depth, string tag)
        {
            if (t == null || depth > 3 || dumpLines > 500) return;
            var rt = t.TryCast<RectTransform>();
            var txt = "";
            try { var tmp = t.GetComponent<Il2CppTMPro.TextMeshProUGUI>(); if (tmp != null) txt = " '" + tmp.text + "'"; } catch { }
            MelonLogger.Msg("[CS3] " + tag + new string(' ', depth * 2) + t.name
                + " act=" + t.gameObject.activeSelf
                + (rt != null ? " ap=" + rt.anchoredPosition.ToString("F1") + " sd=" + rt.sizeDelta.ToString("F1") : "") + txt);
            dumpLines++;
            for (int i = 0; i < t.childCount && dumpLines <= 500; i++)
                DumpDesc(t.GetChild(i), depth + 1, tag);
        }

        // 展开态底板：一块共享的深色矩形，谁展开就盖到谁的格子上（放在 ovBar 层，按钮提到最上层）
        static void BuildPlate()
        {
            if (ovBar == null || openPlate != null) return;
            try
            {
                var pgo = new GameObject("openPlate");
                pgo.transform.SetParent(ovBar, false);
                openPlate = pgo.AddComponent<UnityEngine.UI.Image>();
                openPlate.color = new Color(0.045f, 0.045f, 0.055f, 0.97f);
                openPlate.raycastTarget = false;
                openPlateRt = pgo.GetComponent<RectTransform>();
                openPlateRt.anchorMin = new Vector2(0f, 1f);
                openPlateRt.anchorMax = new Vector2(0f, 1f);
                openPlateRt.pivot = new Vector2(0f, 1f);
                openPlateRt.localScale = Vector3.one;
                pgo.SetActive(false);
                MelonLogger.Msg("[CS4] plate built (ovBar children=" + ovBar.childCount + ")");
            }
            catch (Exception e) { MelonLogger.Warning("[ClothingSorter] plate build failed: " + e.Message); }
        }

        static void PlaceBar()
        {
            if (ovBar == null) return;

            float px = BarX + (prefBarX != null ? prefBarX.Value : 0);
            float py = BarY + (prefOffsetY != null ? prefOffsetY.Value : 0);
            ovBar.anchoredPosition = new Vector2(px, -py);

            float step = BarW / Labels.Length;
            for (int i = 0; i < barButtons.Count; i++)
            {
                var b = barButtons[i];
                if (b == null) continue;
                var rt = b.transform.TryCast<RectTransform>();
                if (rt == null) continue;
                rt.anchorMin = new Vector2(0f, 1f);
                rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0f, 1f);
                rt.sizeDelta = new Vector2(step - 2f, BarH);
                rt.anchoredPosition = new Vector2(step * i, 0f);
            }

            MelonLogger.Msg("[ClothingSorter] bar placed at " + px.ToString("F0") + "," + py.ToString("F0") +
                            " w=" + BarW.ToString("F0"));

            var p2 = InventoryTabPanel.Singleton != null ? InventoryTabPanel.Singleton.tabButtonParent : null;
            for (int d = 0; d < 5 && p2 != null; d++)
            {
                var m1 = p2.GetComponent<UnityEngine.UI.RectMask2D>();
                var m2 = p2.GetComponent<UnityEngine.UI.Mask>();
                var cg = p2.GetComponent<CanvasGroup>();
                MelonLogger.Msg("[CS] MASK" + d + " " + p2.name + " rectMask=" + (m1 != null) + " mask=" + (m2 != null) +
                                " cg=" + (cg != null ? cg.alpha.ToString("F2") : "-") + " active=" + p2.gameObject.activeInHierarchy);
                p2 = p2.parent;
            }
            if (barButtons.Count > 0 && barButtons[0] != null)
            {
                var b0 = barButtons[0];
                MelonLogger.Msg("[CS] BTN0 activeSelf=" + b0.gameObject.activeSelf + " inHier=" + b0.gameObject.activeInHierarchy +
                                " scale=" + b0.transform.localScale.x.ToString("F2"));
            }
        }

        static void DumpLayout(Transform parent)
        {
            try
            {
                var prt = parent.TryCast<RectTransform>();
                if (prt != null)
                    MelonLogger.Msg("[ClothingSorter] parent=" + parent.name + " size=" + prt.sizeDelta + " anchored=" + prt.anchoredPosition + " pos=" + prt.position + " lossy=" + prt.lossyScale);

                for (int i = 0; i < parent.childCount; i++)
                {
                    var c = parent.GetChild(i);
                    var rt = c.TryCast<RectTransform>();
                    MelonLogger.Msg("[ClothingSorter] child[" + i + "] " + c.name +
                                    " active=" + c.gameObject.activeSelf +
                                    (rt != null ? " pos=" + rt.position + " size=" + rt.sizeDelta : ""));
                }
            }
            catch (Exception e) { MelonLogger.Error("[ClothingSorter] dump failed: " + e.Message); }
        }

        static void UpdateBarVisibility()
        {
            if (barButtons.Count == 0 || ovRoot == null) return;
            bool show = IsClothesTabVisible()
                        || (prefDebugBar != null && prefDebugBar.Value);
            if (ovRoot.activeSelf != show) ovRoot.SetActive(show);
            if (show)
            {
                for (int i = 0; i < barButtons.Count; i++)
                {
                    var b = barButtons[i];
                    if (b != null && !b.gameObject.activeSelf) b.gameObject.SetActive(true);
                }
            }
        }

        static void UpdateButtonStates()
        {
            bool dropOpen = dropFor >= 2 && dropFor <= 5;

            // 展开底板：盖到被点格子上，并把该按钮提到最上层，保证文字压在底板上
            if (openPlate != null && openPlateRt != null)
            {
                if (openPlate.gameObject.activeSelf != dropOpen) openPlate.gameObject.SetActive(dropOpen);
                if (dropOpen)
                {
                    float st = BarW / Labels.Length;
                    openPlateRt.sizeDelta = new Vector2(st - 2f, BarH + 1f);      // 下探 1 单位与下拉顶边缝合
                    openPlateRt.anchoredPosition = new Vector2(st * dropFor, 0f);
                    var ob = barButtons[dropFor];
                    if (ob != null) ob.transform.SetAsLastSibling();
                }
            }

            for (int i = 0; i < barButtons.Count; i++)
            {
                var b = barButtons[i];
                if (b == null || b.ButtonText == null) continue;
                var want = LabelFor(i);
                if (b.ButtonText.text != want) b.ButtonText.text = want;   // beat any re-localisation
                b.ButtonText.alignment = Il2CppTMPro.TextAlignmentOptions.Center;

                bool open = (i == dropFor);

                b.ButtonText.color = open ? new Color(0.93f, 0.90f, 0.80f, 1f)          // 展开：浅米色压在深底板上
                                         : (i == (int)Mode ? new Color(0.05f, 0.05f, 0.05f, 1f)
                                                           : new Color(0.32f, 0.32f, 0.32f, 1f));
                if (b.Separator != null && b.Separator.gameObject.activeSelf) b.Separator.gameObject.SetActive(false);
                if (b.Notifier != null && b.Notifier.gameObject.activeSelf) b.Notifier.gameObject.SetActive(false);
                KillDecor(b.transform);
            }

            UpdateDrop();
        }

        static void UpdateDrop()
        {
            if (ovDrop == null || dropRows.Count != 7) return;

            bool open = dropFor >= 2 && dropFor <= 5;
            if (ovDrop.gameObject.activeSelf != open) ovDrop.gameObject.SetActive(open);
            if (!open) { droppedOnce = false; return; }

            // 紧靠母选项：左缘与该按钮左缘齐平；锚点在栏底边，y=+1 表示顶边与栏底重叠 1 画布单位（消缝）
            float step = BarW / Labels.Length;
            float dx = dropFor * step;
            ovDrop.anchoredPosition = new Vector2(dx, 1f);
            ovDrop.sizeDelta = new Vector2(DropW, BarH * 7f + 2f);

            for (int r = 0; r < dropRows.Count; r++)
            {
                var row = dropRows[r];
                if (row == null || row.ButtonText == null) continue;
                string txt = r == 0 ? "全系（不分项）" : SkillName(dropFor, r - 1);
                if (row.ButtonText.text != txt) row.ButtonText.text = txt;
                row.ButtonText.alignment = Il2CppTMPro.TextAlignmentOptions.Left;
                bool sel = (r == 0 && SelSkill[dropFor] < 0) || (r > 0 && SelSkill[dropFor] == r - 1);
                row.ButtonText.color = sel ? new Color(0.05f, 0.05f, 0.05f, 1f)
                                           : new Color(0.34f, 0.34f, 0.34f, 1f);
                if (row.Separator != null && row.Separator.gameObject.activeSelf) row.Separator.gameObject.SetActive(false);
                if (row.Notifier != null && row.Notifier.gameObject.activeSelf) row.Notifier.gameObject.SetActive(false);
                KillDecor(row.transform);
            }

            if (!droppedOnce)
            {
                droppedOnce = true;
                MelonLogger.Msg("[ClothingSorter] dropdown open at x=" + dx.ToString("F0")
                    + " (cell " + Labels[dropFor] + ") / " + (SelSkill[dropFor] < 0 ? "全系" : SkillName(dropFor, SelSkill[dropFor])));
                try
                {
                    if (openPlate != null)
                        MelonLogger.Msg("[CS4] plate act=" + openPlate.gameObject.activeSelf
                            + " col=" + openPlate.color
                            + " rect=" + (openPlateRt != null ? openPlateRt.sizeDelta.x.ToString("F0") + "x" + openPlateRt.sizeDelta.y.ToString("F0")
                                                             + " ap=" + openPlateRt.anchoredPosition.x.ToString("F0") + "," + openPlateRt.anchoredPosition.y.ToString("F0") : "?")
                            + " sib=" + openPlate.transform.GetSiblingIndex() + "/" + (ovBar != null ? ovBar.childCount : -1));
                }
                catch (Exception e) { MelonLogger.Msg("[CS4] dump err " + e.Message); }
            }
        }

        internal static void OnModePicked(int idx)
        {
            Mode = (SortMode)Math.Clamp(idx, 0, Labels.Length - 1);
            if (prefMode != null) prefMode.Value = (int)Mode;
            try { MelonPreferences.Save(); } catch { }   // 立刻落盘，避免强退时丢失
            if (idx < 2 || idx > 5) dropFor = -1;      // 默认顺序/总加成没有子项
            UpdateButtonStates();
            Resort(Mode.ToString());
        }

        internal static void Resort(string why)
        {
            stableHits = 0;
            nextSortTry = 0f;
            MelonLogger.Msg("[ClothingSorter] resort -> " + why + " mouse=" + Input.mousePosition);

            var mgr = InventoryManager.Singleton;
            if (mgr == null) return;

            try
            {
                if (Mode == SortMode.Off)
                {
                    mgr.SortCurrentTab();   // vanilla alphabetical order
                    mgr.ResetTab(ItemTabGroup.CLOTHES);
                }
                else
                {
                    mgr.SortCurrentTab();   // just to obtain the data instance
                    TrySort();
                }
            }
            catch (Exception e)
            {
                MelonLogger.Error("[ClothingSorter] resort failed: " + e);
            }
        }

        // ---------------- scoring ----------------

        internal static int Score(InventoryItem item)
        {
            if (item == null || Mode == SortMode.Off) return 0;

            var effects = item.equipEffects;
            if (effects == null) return 0;

            int sum = 0;
            for (int i = 0; i < effects.Length; i++)
            {
                var e = effects[i];
                if (e == null) continue;
                if (e.parameter <= 0) continue;

                int kind = (int)e.effect;
                AbilityType ability;
                if (kind == 1)                                   // STAT_BONUS
                    ability = e.abilityType;
                else if (kind == 2 || kind == 18 || kind == 19)  // SKILL_BONUS / variants
                    ability = Skill.GetAbility(e.skillType);
                else
                    continue;

                if (Mode == SortMode.Total)
                    sum += e.parameter;
                else if ((int)ability == (int)Mode - 1)
                {
                    int sel = SelSkill[(int)Mode];
                    if (sel < 0)
                    {
                        sum += e.parameter;                       // 全系：按属性汇总
                    }
                    else
                    {
                        int want = SkillTable[(int)Mode][sel];
                        if (kind == 1) sum += e.parameter;         // +属性 对旗下每个子技能都有效
                        else
                        {
                            int st = (int)e.skillType;
                            if (st == want) sum += e.parameter;
                            else if (want == 21 && st >= 22 && st <= 25) sum += e.parameter;   // 感知的四个感官子项
                        }
                    }
                }
            }
            return sum;
        }

        // ---------------- sorting ----------------

        internal static void TrySort()
        {
            var data = lastData;
            if (data == null) return;

            var mgr = InventoryManager.Singleton;
            if (mgr == null) return;

            try
            {
                var tabT = mgr.GetTabTransform(ItemTabGroup.CLOTHES);
                if (tabT == null) return;

                var map = new Dictionary<string, InventoryItem>();
                foreach (var d in tabT.GetComponentsInChildren<UIDraggable>(true))
                {
                    if (d == null) continue;
                    InventoryItem it = null;
                    try { it = d.item; } catch { }
                    if (it == null || string.IsNullOrEmpty(it.listName)) continue;
                    if (!map.ContainsKey(it.listName)) map[it.listName] = it;
                }

                if (map.Count == 0) return;

                var tabs = data.GetTabsForPeristence();
                if (tabs == null || !tabs.ContainsKey(ItemTabGroup.CLOTHES)) return;
                var dict = tabs[ItemTabGroup.CLOTHES];
                if (dict == null) return;

                var slots = new List<int>();
                var names = new List<string>();
                int lastSeen = -1;
                for (int i = 0; i < 512; i++)
                {
                    if (dict.ContainsKey(i))
                    {
                        var v = dict[i];
                        if (!string.IsNullOrEmpty(v)) { slots.Add(i); names.Add(v); lastSeen = i; }
                    }
                    else if (lastSeen >= 0 && i > lastSeen + 96) break;
                }
                if (names.Count < 2) return;

                var key = new string[names.Count];
                var score = new int[names.Count];
                for (int i = 0; i < names.Count; i++)
                {
                    key[i] = names[i];
                    InventoryItem it;
                    score[i] = map.TryGetValue(names[i], out it) ? Score(it) : -1;
                }

                var idxs = new List<int>();
                for (int i = 0; i < names.Count; i++) idxs.Add(i);
                idxs.Sort((a, b) =>
                {
                    int c = score[b].CompareTo(score[a]);
                    return c != 0 ? c : string.CompareOrdinal(key[a], key[b]);
                });

                var want = new List<string>(names.Count);
                foreach (int i in idxs) want.Add(key[i]);

                bool same = true;
                for (int i = 0; i < want.Count; i++)
                    if (!string.Equals(want[i], names[i], StringComparison.Ordinal)) { same = false; break; }

                if (same)
                {
                    if (stableHits < 3) stableHits++;
                    if (stableHits == 1 && !loggedOnce)
                    {
                        loggedOnce = true;
                        MelonLogger.Msg("[ClothingSorter] order stable, " + want.Count + " items, top=" + want[0] + " score=" + score[idxs[0]]);
                    }
                    return;
                }

                stableHits = 0;
                dict.Clear();
                for (int i = 0; i < slots.Count; i++) dict[slots[i]] = want[i];

                mgr.ResetTab(ItemTabGroup.CLOTHES);
                MelonLogger.Msg("[ClothingSorter] reordered " + want.Count + " items, top=" + want[0] + " score=" + score[idxs[0]]);
            }
            catch (Exception e)
            {
                MelonLogger.Error("[ClothingSorter] sort failed: " + e);
            }
        }
    }

    [HarmonyPatch]
    internal static class SortTabPatch
    {
        static System.Reflection.MethodBase TargetMethod()
        {
            var t = typeof(Il2Cpp.TabbedSlotData<ItemTabGroup, InventoryItem, InventoryItemList>);
            return AccessTools.Method(t, "SortTab");
        }

        static bool Prefix(Il2Cpp.TabbedSlotData<ItemTabGroup, InventoryItem, InventoryItemList> __instance, ItemTabGroup tab)
        {
            if (ClothingSorterMod.Mode == SortMode.Off) return true;
            if (tab != ItemTabGroup.CLOTHES) return true;

            // remember the data instance, then suppress the vanilla alphabetical sort
            ClothingSorterMod.lastData = __instance;
            return false;
        }
    }
}
