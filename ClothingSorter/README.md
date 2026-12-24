# Clothing Sorter — 极乐迪斯科服装排序 Mod

按游戏内属性自动给「服装」页签的物品排序。纯内存重排，**不修改存档**。

## 当前状态

* 环境：Steam 版 Disco Elysium（Final Cut，IL2CPP）+ MelonLoader 0.7.5
* 已安装：`Mods\ClothingSorter.dll`
* 已验证：服装页 43 件物品按 6 种模式正确重排（总加成→Mega-Binoculars +2，智力→同款，心理→Biker 眼镜 +1，体格→Angry Pants +2 / Garden Gloves +1，默认→原版字母序）

## 使用

打开背包进入服装页，**标题条正下方**会出现一条与标题条同宽的排序栏，6 个按钮横向均分：

| 按钮 | 含义 |
| --- | --- |
| 默认顺序 | 原版字母序 |
| 总加成 | 所有属性的正向加成之和 |
| 智力 / 心理 / 体格 / 敏捷 | 该系属性的正向加成之和 |

### 子技能下拉（第三轮）

点「智力 / 心理 / 体格 / 敏捷」时，下方会展开该系 **6 个子技能 + 1 行「全系（不分项）」** 的下拉菜单，
菜单**左缘与被点按钮左缘齐平、顶边与排序栏底边贴合**（1 画布单位重叠消缝，视觉上像从按钮里长出来），按子技能加成重新排序：

| 属性 | 子技能（按角色面板顺序，依次 0-5） |
| --- | --- |
| 智力 | 逻辑思维 / 博学多闻 / 能说会道 / 故弄玄虚 / 标新立异 / 见微知著 |
| 心理 | 意志 / 内陆帝国 / 共情 / 权威 / 精神交流 / 暗示 |
| 体格 | 耐力 / 疼痛耐受 / 物理仪器 / 电气化学 / 半明半暗 / 颤栗 |
| 敏捷 | 手眼协调 / 感知 / 反应速度 / 机敏 / 交涉 / 沉着 |

* 名字取自游戏本地化（`Skill.SkillTypeToLocalizedName`），所以和角色面板一致，随游戏语言变化。
* 选中后按钮文字变成子技能名（如「智力」显示为「逻辑思维」），下拉里当前项加粗变黑。
* 已选子技能时，**+属性** 的加成也计入（+1 智力 对旗下每个智力子技能都有效）；
  +技能 的加成只在命中该子技能时计入；**感知**额外把听觉/视觉/嗅觉/味觉四个感官子项算进去。
* 再点同一条按钮 / 按 `Esc` / 右键 → 收起。收起后不清选择。
* **展开中的属性按钮会反色**：格子压成深色底、文字转浅米色，和下拉面板连成一个整体，一眼能看出当前展开的是哪个。
* 选择写入 `SkillINT / SkillPSY / SkillFYS / SkillMOT`，下次进游戏保留。

* 点一下即刻重排，当前选择写入 MelonPreferences，下次进游戏保留。
* `F6` 循环切换模式（不用鼠标时）。
* 没有对应加成的衣服**排到列表末尾**，不会被隐藏、不会被改数据。

## 排序规则

1. 遍历物品的 `CharacterEffect[] equipEffects`。
2. `STAT_BONUS` 取 `abilityType`；`SKILL_BONUS`（含 `SKILL_BONUS_WITHOUT_SHIRT` / `WHEN_UNARMED`）经 `Skill.GetAbility(skillType)` 归到四大属性。
3. 只累加 `parameter > 0` 的加成（负值不参与，符合「总正加成」口径）。
4. 分数降序；同分按 `listName` 序数比较，保证顺序稳定。

## 实现要点（踩过的坑）

* 泛型抽象方法 `TabbedSlotData<...>.GetLibrary()` 在 IL2CPP 侧没有 AOT 代码，经 Il2CppInterop 代理直调会抛
  `ExecutionEngineException: ... for which no ahead of time (AOT) code was generated`。
  **绕法**：不调用它。物品对象改为从页签槽位上的 `UIDraggable.item` 反查，只用 `GetTabsForPeristence()` 读写槽位表。
* `InventoryItem.CompareTo` 在运行期没有任何调用点，patch 它无效。
* 互操作程序集给所有游戏类型加了 `Il2Cpp` 前缀命名空间（`Il2CppSunshine.InventoryManager` 等），open generic 不能用 using 别名，必须写全名。
* 按钮委托：`UnityAction` 是代理类不是 C# 委托，`new UnityAction(lambda)` 编不过；用 `System.Action` 变量依赖 `op_Implicit(Action→UnityAction)`。
* `TabbedSlotData.SortTab` 的 Harmony Prefix 在非「默认顺序」模式下直接 `return false` 抑制原版字母序排序，真正的重排在 mod 自己的轮询里做（拿到 `__instance` 后改字典再 `ResetTab`）。

### UI 层的坑（第二轮）

* **游戏 UI 的 `Transform.position` / `lossyScale` 经 interop 读出来是坏值**（大量元素都报 ~1,49、scale 0.00），
  只有 `rect` / `anchorMin` / `anchorMax` / `pivot` / `anchoredPosition` / `sizeDelta` 可信。
  任何基于 `TransformPoint` / `WorldToScreenPoint` 的屏幕坐标换算全部作废。
* 把克隆按钮挂进 `InventoryTabPanel.tabButtonParent` 会被游戏自己的页签布局器反复改写位置，
  且随面板状态被禁用 → 表现为「能点但看不见」。
* 最终方案：**自建 Screen Space Overlay Canvas**（sortingOrder 8000 + CanvasScaler + GraphicRaycaster），
  6 个按钮由 `tabButtonTemplate` 克隆而来（保留原生美术与点击手感），挂在 overlay 上按画布单位定位，
  不再受游戏侧布局与状态影响。文字每帧重写一次，防止被 `Localize` 组件改回「显示全部」。

## 安装 / 重新编译

```
# 依赖（已就位）：MelonLoader 0.7.5 + 便携 .NET 6 运行时
#   MelonLoader\Dependencies\dotnet\  (host\fxr\6.0.36 + shared\Microsoft.NETCore.App\6.0.36)
#   MelonLoader\Il2CppAssemblies\     (119 个互操作 dll)

# 重新编译（SDK 在 %TEMP%\de_mod\tools\sdk6）
%TEMP%\de_mod\tools\sdk6\dotnet.exe build "E:\steam\steamapps\common\Disco Elysium\ClothingSorter\ClothingSorter.csproj" -c Release

# 部署（游戏运行时 dll 被占用，先退出游戏）
copy /Y "...\ClothingSorter\bin\Release\ClothingSorter.dll" "...\Mods\ClothingSorter.dll"
```

## 配置

`UserData\MelonPreferences.cfg` 的 `[ClothingSorter]` 段：

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `Mode` | 0 | 0=默认顺序 1=总加成 2=智力 3=心理 4=体格 5=敏捷 |
| `SkillINT` | -1 | 智力子技能：-1=全系，0-5=上表顺序 |
| `SkillPSY` | -1 | 心理子技能 |
| `SkillFYS` | -1 | 体格子技能 |
| `SkillMOT` | -1 | 敏捷子技能 |
| `BarOffsetX` | 0 | 排序栏横向微调（正数向右） |
| `BarOffsetY` | 0 | 排序栏纵向微调（正数向下） |
| `DebugShowBar` | false | 关闭服装页也显示排序栏，并输出 UI 层级诊断 |
| `DebugOpenClothes` | false | 打开背包时自动切到服装页 |

位置基准（画布单位，屏幕 2560×1440 基准）：`BarX=4, BarY=142, BarW=565, BarH=26`。
觉得偏了就直接改 `BarOffsetX` / `BarOffsetY`，不用重新编译。

### 下拉菜单的坑（第三轮）

* 下拉一开始挂在 overlay 画布根下、用画布绝对坐标定位，日志里 `active=True / size 190x186 / bg alpha 1` 全对，
  **但屏幕上一个像素都没有**。改成把下拉挂到**排序栏自身**下、用 `anchoredPosition` 相对定位（栏的坐标系已被证明可靠）后立刻正常。
* 模板克隆体里那个细竖线 `|` 不是 `Separator`（它是 `/` 字形），而是 `ButtonText/SelectionMarker`（1.9×16.3 的小竖条）。
  要按名字递归关掉 `SelectionMarker` / `Separator` / `Notifier`，并且每帧复关（游戏会自己再打开）。
* 克隆按钮里的 `ContentSizeFitter` 会按文字长度把 `ButtonText` 撑到 100+ 宽（格子只有 92 宽），互相压字。
  解法：禁用所有 `ContentSizeFitter` / `*LayoutGroup`，把 `TabButton` 与其 `ButtonText` 的锚点拉成 `0..1` 铺满格子，再关掉字体自适应溢出。
* **展开态的深色格子不能塞进按钮里**：克隆出来的页签按钮内部只有 `SelectionMarker` / `NotifierImage` 两个装饰图，
  没有任何底图；往 `TabButton` 里加 `Image` 会被上层元素吃掉，屏幕上看不见（组件状态却全是 True / alpha 1）。
  正确做法：在**排序栏这一层**放一块共享 `Image` 当底板，展开时挪到对应格子，并把该按钮 `SetAsLastSibling()` 提到最上层让文字压住底板。
* `Image` 在运行期用 `Sprite.Create` 生成的精灵**不绘制**（配合 `Texture2D` 也一样）；不给 `sprite`、只用 `color` 的纯色 `Image` 反而正常。
  底板因此不设 sprite。

## 调试
日志：`MelonLoader\Latest.log`，前缀 `[ClothingSorter]`。

## 已知限制

* 只作用于「服装」页签；道具 / 可售 / 阅读页签保持原版顺序。
* 排序发生在打开服装页时以及切换模式时；穿着状态由游戏自身的逻辑处理，不受排序影响。
* 排序后游戏会重建一次槽位，会有一次极短的重绘（不到 1 帧的视觉跳变）。
* 排序栏是独立的 overlay 层，跟随屏幕固定位置（不进背包不显示），缩放窗口后位置不跟随 UI 自适应，可用偏移量校正。
* 排序栏每格宽约 92 画布单位，超过 4 个汉字的子技能名会自动缩小字号；个别名字（如「手眼协调」）会比邻居略紧。
* 下拉固定宽 190。点「体格 / 敏捷」时面板右端会越过排序栏右缘（仍完整在屏幕内）——这是刻意取舍：
  始终保证面板左缘紧贴被点按钮，而不是为了不出栏去向左挪。
