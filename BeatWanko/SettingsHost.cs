using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BeatSaberMarkupLanguage;
using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.Components;
using BeatSaberMarkupLanguage.Components.Settings;
using BeatSaberMarkupLanguage.Parser;
using BeatSaberMarkupLanguage.Util;
using HMUI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BeatWanko;

internal sealed class SettingsHost
{
	private enum KeyboardTarget
	{
		None = 0,
		MinNps = 1,
		MaxNps = 2,
		MinLength = 3,
		MaxLength = 4,
		MinBpm = 5,
		MaxBpm = 6,
		MinNjs = 7,
		MaxNjs = 8,
		MinSsStars = 9,
		MaxSsStars = 10,
		MinBlStars = 11,
		MaxBlStars = 12,
		MinRating = 13,
		MaxRating = 14,
		MinUpvotes = 15,
		MinUploadYear = 16,
		SearchKeyword = 17,
		IntervalSeconds = 18,
		DownloadTimeout = 19,
		PostDownloadWait = 20,
		SavePresetName = 21
	}

	private sealed class PresetRowHost
	{
		public SettingsHost Owner;

		public string PresetId;

		[UIComponent("row-root")]
		public HorizontalLayoutGroup Root;

		[UIComponent("preset-name")]
		public TextMeshProUGUI NameText;

		[UIComponent("preset-count")]
		public TextMeshProUGUI CountText;

		[UIAction("start-preset")]
		public void OnStartPreset()
		{
			Owner?.StartSavedPreset(PresetId);
		}

		[UIAction("load-preset")]
		public void OnLoadPreset()
		{
			Owner?.LoadSavedPreset(PresetId);
		}

		[UIAction("delete-preset")]
		public void OnDeletePreset()
		{
			Owner?.PromptDeleteSavedPreset(PresetId);
		}
	}

	private sealed class TagToggleCellHost
	{
		public Action<string> OnClicked;

		public string Slug;

		public string Label;

		[UIComponent("cell-btn")]
		public Button Button;

		[UIAction("toggle-tag")]
		public void OnToggleTag()
		{
			OnClicked?.Invoke(Slug);
		}
	}

	private sealed class ScrollViewAutoRefresh : MonoBehaviour
	{
		public ScrollView TargetScrollView;

		private Coroutine _refreshCoroutine;

		private void OnEnable()
		{
			if (!gameObject.activeInHierarchy)
			{
				return;
			}
			if (_refreshCoroutine != null)
			{
				StopCoroutine(_refreshCoroutine);
			}
			_refreshCoroutine = StartCoroutine(RefreshNextFrame());
		}

		private void OnDisable()
		{
			if (_refreshCoroutine != null)
			{
				StopCoroutine(_refreshCoroutine);
				_refreshCoroutine = null;
			}
		}

		private IEnumerator RefreshNextFrame()
		{
			yield return null;
			_refreshCoroutine = null;
			RefreshScrollViewImmediate(TargetScrollView);
		}
	}

	private const string PresetRowTemplateBsml =
		"<horizontal id=\"row-root\" pref-width=\"96\" min-height=\"5.8\" pref-height=\"5.8\" spacing=\"0.8\" child-control-height=\"true\" child-expand-height=\"false\" child-control-width=\"true\" child-expand-width=\"false\" child-align=\"MiddleLeft\">" +
		"<text id=\"preset-name\" text=\"\" font-size=\"3.2\" align=\"MidlineLeft\" overflow-mode=\"Ellipsis\" word-wrapping=\"false\" />" +
		"<text id=\"preset-count\" text=\"\" font-size=\"3.0\" color=\"#9CE5FF\" align=\"MidlineRight\" word-wrapping=\"false\" />" +
		"<button id=\"preset-start\" text=\"▶ 開始\" on-click=\"start-preset\" font-size=\"3.0\" min-width=\"12.5\" pref-width=\"12.5\" min-height=\"5.2\" pref-height=\"5.2\" pad=\"0\" />" +
		"<button id=\"preset-load\" text=\"読込\" on-click=\"load-preset\" font-size=\"3.0\" min-width=\"9.2\" pref-width=\"9.2\" min-height=\"5.2\" pref-height=\"5.2\" pad=\"0\" />" +
		"<button id=\"preset-delete\" text=\"削除\" on-click=\"delete-preset\" font-size=\"3.0\" min-width=\"9.2\" pref-width=\"9.2\" min-height=\"5.2\" pref-height=\"5.2\" pad=\"0\" />" +
		"</horizontal>";

	private const string TagButtonTemplateBsml =
		"<button id=\"cell-btn\" text=\"\" on-click=\"toggle-tag\" font-size=\"3.0\" min-width=\"23.0\" pref-width=\"23.0\" min-height=\"6.4\" pref-height=\"6.4\" pad=\"0\" />";

	private static readonly FieldInfo TextSliderValueTextField = typeof(TextSlider).GetField("_valueText", BindingFlags.Instance | BindingFlags.NonPublic);

	private static readonly FieldInfo SimpleTextDropdownTextField = typeof(SimpleTextDropdown).GetField("_text", BindingFlags.Instance | BindingFlags.NonPublic);

	private static readonly FieldInfo DropdownTableViewField = typeof(DropdownWithTableView).GetField("_tableView", BindingFlags.Instance | BindingFlags.NonPublic);

	private static readonly FieldInfo DropdownButtonField = typeof(DropdownWithTableView).GetField("_button", BindingFlags.Instance | BindingFlags.NonPublic);

	private const int YearUnlimitedSliderValue = 2017;

	private const int MinUploadYearFloor = 2018;

	private const int MaxUploadYearCeiling = 2026;

	public const string DefaultLeaderboardWebUrl = "https://beatwanko.pages.dev/";

	public static readonly SettingsHost Instance = new SettingsHost();

	private static readonly string[] DifficultyNames = new string[5] { "Easy", "Normal", "Hard", "Expert", "ExpertPlus" };

	private static readonly (CharacteristicFilter Value, string Label)[] CharacteristicItems = new (CharacteristicFilter, string)[]
	{
		(CharacteristicFilter.All, "すべて"),
		(CharacteristicFilter.StandardOnly, "Standard のみ"),
		(CharacteristicFilter.OneSaber, "One Saber"),
		(CharacteristicFilter.NoArrows, "No Arrows"),
		(CharacteristicFilter.Degree90, "90 Degree"),
		(CharacteristicFilter.Degree360, "360 Degree"),
		(CharacteristicFilter.Lightshow, "Lightshow"),
		(CharacteristicFilter.Lawless, "Lawless")
	};

	private static readonly (OwnershipFilter Value, string Label)[] OwnershipItems = new (OwnershipFilter, string)[]
	{
		(OwnershipFilter.All, "すべて（未所持含む）"),
		(OwnershipFilter.OwnedOnly, "所持済みのみ"),
		(OwnershipFilter.UnownedOnly, "未所持のみ")
	};

	private static readonly (RankedFilter Value, string Label)[] RankedItems = new (RankedFilter, string)[]
	{
		(RankedFilter.All, "すべて"),
		(RankedFilter.ScoreSaberRanked, "ScoreSaber Ranked"),
		(RankedFilter.BeatLeaderRanked, "BeatLeader Ranked"),
		(RankedFilter.AnyRanked, "いずれか Ranked"),
		(RankedFilter.UnrankedOnly, "Unranked のみ")
	};

	private static readonly (ModRequirementFilter Value, string Label)[] ModReqItems = new (ModRequirementFilter, string)[]
	{
		(ModRequirementFilter.AutoDetect, "自動検出（導入時許可）"),
		(ModRequirementFilter.Exclude, "常に除外"),
		(ModRequirementFilter.RequireOnly, "必須譜面のみ")
	};

	private static readonly (ChromaFilter Value, string Label)[] ChromaItems = new (ChromaFilter, string)[]
	{
		(ChromaFilter.Allow, "許可"),
		(ChromaFilter.Exclude, "除外"),
		(ChromaFilter.RequireOnly, "必須譜面のみ")
	};

	internal BSMLParserParams ParserParams;

	private readonly List<PresetRowHost> _presetRows = new List<PresetRowHost>();

	private readonly Dictionary<string, TagToggleCellHost> _genreCells = new Dictionary<string, TagToggleCellHost>(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, TagToggleCellHost> _styleCells = new Dictionary<string, TagToggleCellHost>(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, int> _officialCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, int> _savedCounts = new Dictionary<string, int>(StringComparer.Ordinal);

	private readonly HashSet<int> _scaledTmpIds = new HashSet<int>();

	private readonly HashSet<int> _hookedDropdownIds = new HashSet<int>();

	private float _tabTargetFontSize;

	private bool _suppressUiCallbacks;

	private bool _dataReadySubscribed;

	private int _customCount = -1;

	private int _customCountGeneration;

	private int _presetCountGeneration;

	private Coroutine _customCountDebounceCoroutine;

	private KeyboardTarget _activeKeyboardTarget = KeyboardTarget.None;

	private string _keyboardText = string.Empty;

	private Action _pendingConfirmAction;

	private static PluginConfig Cfg => PluginConfig.Instance ?? new PluginConfig();

	private static FilterCriteria CustomFilter => Cfg.GetCustomFilter();

	[UIObject("settings-root")]
	public GameObject SettingsRoot = null;

	[UIComponent("header-title")]
	public TextMeshProUGUI HeaderTitleText;

	[UIObject("start-status-row")]
	public GameObject StartStatusRow;

	[UIComponent("start-status")]
	public TextMeshProUGUI StartStatusText;

	[UIComponent("main-tab-selector")]
	public TabSelector MainTabSelector;

	[UIComponent("mod-detect-info")]
	public TextMeshProUGUI ModDetectInfoText;

	[UIComponent("official-btn-jpop-beginner")]
	public Button OfficialBtnJpopBeginner;

	[UIComponent("official-btn-jpop-intermediate")]
	public Button OfficialBtnJpopIntermediate;

	[UIComponent("official-btn-jpop-advanced")]
	public Button OfficialBtnJpopAdvanced;

	[UIComponent("official-btn-world-beginner")]
	public Button OfficialBtnWorldBeginner;

	[UIComponent("official-btn-world-intermediate")]
	public Button OfficialBtnWorldIntermediate;

	[UIComponent("official-btn-world-advanced")]
	public Button OfficialBtnWorldAdvanced;

	[UIComponent("my-presets-header")]
	public TextMeshProUGUI MyPresetsHeaderText;

	[UIComponent("my-presets-scroll")]
	public ScrollView MyPresetsScrollView;

	[UIComponent("my-presets-container")]
	public VerticalLayoutGroup MyPresetsContainer;

	[UIComponent("my-presets-empty")]
	public TextMeshProUGUI MyPresetsEmptyText;

	[UIComponent("ranking-web-url")]
	public TextMeshProUGUI RankingWebUrlText;

	[UIComponent("custom-count-text")]
	public TextMeshProUGUI CustomCountText;

	[UIComponent("custom-scroll")]
	public ScrollView CustomScrollView = null;

	[UIComponent("settings-scroll")]
	public ScrollView SettingsScrollView = null;

	[UIComponent("genre-summary-text")]
	public TextMeshProUGUI GenreSummaryText;

	[UIComponent("style-summary-text")]
	public TextMeshProUGUI StyleSummaryText;

	[UIComponent("keyword-summary-text")]
	public TextMeshProUGUI KeywordSummaryText;

	[UIComponent("post-download-wait-info")]
	public TextMeshProUGUI PostDownloadWaitInfoText;

	[UIComponent("shared-keyboard")]
	public ModalKeyboard SharedKeyboard;

	[UIComponent("genre-grid-container")]
	public VerticalLayoutGroup GenreGridContainer;

	[UIComponent("style-grid-container")]
	public VerticalLayoutGroup StyleGridContainer;

	[UIComponent("confirm-title")]
	public TextMeshProUGUI ConfirmTitleText;

	[UIComponent("confirm-message")]
	public TextMeshProUGUI ConfirmMessageText;

	[UIComponent("confirm-ok-btn")]
	public Button ConfirmOkButton;

	[UIAction("#post-parse")]
	public void OnPostParse()
	{
		try
		{
			if (!_dataReadySubscribed)
			{
				_dataReadySubscribed = true;
				SongDetailsBridge.OnDataReady += HandleSongDetailsReady;
				BlRankedCatalog.OnCatalogReady += HandleSongDetailsReady;
			}
			if (HeaderTitleText != null)
			{
				HeaderTitleText.text = "BeatWanko（わんこそばチャレンジ）v" + LeaderboardClient.ModVersion;
			}
			BuildTagGrid(GenreGridContainer, FilterCriteria.GenreDefinitions, _genreCells, OnGenreCellClicked);
			BuildTagGrid(StyleGridContainer, FilterCriteria.MapStyleDefinitions, _styleCells, OnStyleCellClicked);
			ConfigureScrollViewContainers();
			EnsureScrollViewAutoRefresh(MyPresetsScrollView);
			EnsureScrollViewAutoRefresh(CustomScrollView);
			EnsureScrollViewAutoRefresh(SettingsScrollView);
			EnhanceAllSettingControlFonts();
			RefreshStatusVisibility();
			RefreshRankingWebUrlText();
			OnViewActivated();
		}
		catch (Exception ex)
		{
			Plugin.Log?.Warn("[BeatWanko] SettingsHost OnPostParse warning: " + ex.Message);
		}
	}

	internal void OnViewActivated()
	{
		try
		{
			Cfg.EnsureMigrated();
			SyncAllUiFromConfig();
			EnhanceAllSettingControlFonts();
			RefreshModDetectionInfo();
			RefreshPostDownloadWaitInfo(forceRefresh: true);
			RefreshOfficialPresetButtonTexts();
			RebuildMyPresetsList();
			RefreshCustomFilterSummaries();
			RefreshCustomCountLabel();
			RefreshScrollViewImmediate(CustomScrollView);
			RefreshScrollViewImmediate(SettingsScrollView);
			ScheduleCustomCandidateCount(immediate: true);
			TriggerAllPresetCountsAsync();
		}
		catch (Exception ex)
		{
			Plugin.Log?.Warn("[BeatWanko] OnViewActivated failed: " + ex.Message);
		}
	}

	private void ConfigureScrollViewContainers()
	{
		try
		{
			if (MyPresetsContainer != null)
			{
				ContentSizeFitter fitter = ((Component)MyPresetsContainer).GetComponent<ContentSizeFitter>();
				if (fitter != null)
				{
					fitter.enabled = false;
				}
				LayoutElement containerLe = ((Component)MyPresetsContainer).GetComponent<LayoutElement>() ?? ((Component)MyPresetsContainer).gameObject.AddComponent<LayoutElement>();
				containerLe.minWidth = 96f;
				containerLe.preferredWidth = 96f;
				containerLe.minHeight = -1f;
				containerLe.preferredHeight = -1f;
				containerLe.flexibleHeight = 0f;
				Transform parent = ((Component)MyPresetsContainer).transform.parent;
				if (parent != null)
				{
					VerticalLayoutGroup vlg = parent.GetComponent<VerticalLayoutGroup>();
					if (vlg != null)
					{
						vlg.childControlHeight = true;
						vlg.childForceExpandHeight = false;
						vlg.childControlWidth = true;
						vlg.childForceExpandWidth = false;
						vlg.childAlignment = TextAnchor.UpperCenter;
					}
				}
			}
			EnforceScrollContentContainerLayout(CustomScrollView);
			EnforceScrollContentContainerLayout(SettingsScrollView);
		}
		catch (Exception ex)
		{
			Plugin.Log?.Warn("[BeatWanko] ConfigureScrollViewContainers warning: " + ex.Message);
		}
	}

	private static void EnforceScrollContentContainerLayout(ScrollView scrollView)
	{
		if ((UnityEngine.Object)(object)scrollView == null)
		{
			return;
		}
		RectTransform contentTf = scrollView.contentTransform;
		if (contentTf == null || contentTf.childCount <= 0)
		{
			return;
		}
		VerticalLayoutGroup vlg = contentTf.GetChild(0).GetComponent<VerticalLayoutGroup>();
		if (vlg != null)
		{
			vlg.childControlHeight = true;
			vlg.childForceExpandHeight = false;
			vlg.childControlWidth = true;
			vlg.childForceExpandWidth = false;
			vlg.childAlignment = TextAnchor.UpperCenter;
		}
	}

	private static void EnsureScrollViewAutoRefresh(ScrollView scrollView)
	{
		if ((UnityEngine.Object)(object)scrollView == null)
		{
			return;
		}
		ScrollViewAutoRefresh refresher = ((Component)(object)scrollView).GetComponent<ScrollViewAutoRefresh>() ?? ((Component)(object)scrollView).gameObject.AddComponent<ScrollViewAutoRefresh>();
		refresher.TargetScrollView = scrollView;
	}

	private static void RefreshScrollViewImmediate(ScrollView scrollView)
	{
		try
		{
			if ((UnityEngine.Object)(object)scrollView == null || !((Component)(object)scrollView).gameObject.activeInHierarchy)
			{
				return;
			}
			float prevPos = scrollView.position;
			RectTransform contentTf = scrollView.contentTransform;
			if (contentTf != null)
			{
				if (contentTf.childCount > 0 && contentTf.GetChild(0) is RectTransform innerRt)
				{
					LayoutRebuilder.ForceRebuildLayoutImmediate(innerRt);
				}
				LayoutRebuilder.ForceRebuildLayoutImmediate(contentTf);
			}
			Canvas.ForceUpdateCanvases();
			scrollView.UpdateContentSize();
			float maxPos = Mathf.Max(0f, scrollView.scrollableSize);
			scrollView.ScrollTo(Mathf.Clamp(prevPos, 0f, maxPos), animated: false);
		}
		catch
		{
		}
	}

	private void EnhanceAllSettingControlFonts()
	{
		try
		{
			GameObject root = SettingsRoot != null ? SettingsRoot : (HeaderTitleText != null ? HeaderTitleText.transform.root.gameObject : null);
			if (root == null)
			{
				return;
			}
			ToggleSetting[] toggles = root.GetComponentsInChildren<ToggleSetting>(includeInactive: true);
			for (int i = 0; i < toggles.Length; i++)
			{
				ToggleSetting toggle = toggles[i];
				if (toggle != null)
				{
					BumpTmpFontSizeOnce(toggle.TextMesh, 0.4f, 3.6f, 4.4f, allowAutoSize: true, 2.8f);
				}
			}

			DropDownListSetting[] dropdowns = root.GetComponentsInChildren<DropDownListSetting>(includeInactive: true);
			for (int i = 0; i < dropdowns.Length; i++)
			{
				DropDownListSetting dd = dropdowns[i];
				if (dd == null)
				{
					continue;
				}
				Transform parentTf = dd.transform.parent;
				if (parentTf != null)
				{
					Transform labelTf = parentTf.Find("Label");
					if (labelTf != null)
					{
						BumpTmpFontSizeOnce(labelTf.GetComponent<TMP_Text>(), 0.4f, 3.6f, 4.4f, allowAutoSize: true, 2.8f);
					}
				}
				if (dd.Dropdown != null)
				{
					TMP_Text valTmp = SimpleTextDropdownTextField?.GetValue(dd.Dropdown) as TMP_Text;
					BumpTmpFontSizeOnce(valTmp, 0.4f, 3.4f, 4.2f, allowAutoSize: true, 2.6f);
					HookDropdownPopup(dd.Dropdown);
				}
			}

			GenericSliderSetting[] sliders = root.GetComponentsInChildren<GenericSliderSetting>(includeInactive: true);
			for (int i = 0; i < sliders.Length; i++)
			{
				GenericSliderSetting slider = sliders[i];
				if (slider == null)
				{
					continue;
				}
				Transform titleTf = slider.transform.Find("Title");
				if (titleTf != null)
				{
					BumpTmpFontSizeOnce(titleTf.GetComponent<TMP_Text>(), 0.4f, 3.6f, 4.4f, allowAutoSize: true, 2.8f);
				}
				TMP_Text valTmp = slider.Slider != null
					? (TextSliderValueTextField?.GetValue(slider.Slider) as TMP_Text ?? slider.Slider.GetComponentInChildren<TMP_Text>(includeInactive: true))
					: null;
				BumpTmpFontSizeOnce(valTmp, 0.4f, 3.4f, 4.2f, allowAutoSize: false);
			}

			ConfigureOfficialButtonTypography(OfficialBtnJpopBeginner);
			ConfigureOfficialButtonTypography(OfficialBtnJpopIntermediate);
			ConfigureOfficialButtonTypography(OfficialBtnJpopAdvanced);
			ConfigureOfficialButtonTypography(OfficialBtnWorldBeginner);
			ConfigureOfficialButtonTypography(OfficialBtnWorldIntermediate);
			ConfigureOfficialButtonTypography(OfficialBtnWorldAdvanced);

			EnhanceTabSelectorTypography();
		}
		catch (Exception ex)
		{
			Plugin.Log?.Warn("[BeatWanko] EnhanceAllSettingControlFonts warning: " + ex.Message);
		}
	}

	private void BumpTmpFontSizeOnce(TMP_Text tmp, float delta, float minTarget, float maxTarget, bool allowAutoSize, float autoSizeMin = 2.6f)
	{
		if (tmp == null || !_scaledTmpIds.Add(tmp.GetInstanceID()))
		{
			return;
		}
		float baseSize = tmp.enableAutoSizing ? Mathf.Max(tmp.fontSize, tmp.fontSizeMax) : tmp.fontSize;
		if (baseSize <= 0.1f)
		{
			baseSize = 3.5f;
		}
		float target = Mathf.Clamp(baseSize + delta, minTarget, maxTarget);
		if (allowAutoSize)
		{
			tmp.enableAutoSizing = true;
			tmp.fontSizeMin = Mathf.Min(autoSizeMin, target);
			tmp.fontSizeMax = target;
			tmp.fontSize = target;
			tmp.enableWordWrapping = false;
			tmp.overflowMode = TextOverflowModes.Ellipsis;
		}
		else
		{
			if (tmp.enableAutoSizing)
			{
				tmp.fontSizeMax = Mathf.Max(tmp.fontSizeMax, target);
				tmp.fontSizeMin = Mathf.Min(tmp.fontSizeMin + delta, target);
			}
			tmp.fontSize = target;
		}
	}

	private void ConfigureOfficialButtonTypography(Button button)
	{
		if (button == null)
		{
			return;
		}
		TMP_Text tmp = button.GetComponentInChildren<TMP_Text>(includeInactive: true);
		if (tmp == null || !_scaledTmpIds.Add(tmp.GetInstanceID()))
		{
			return;
		}
		tmp.enableWordWrapping = false;
		tmp.overflowMode = TextOverflowModes.Ellipsis;
		tmp.enableAutoSizing = true;
		tmp.fontSizeMin = 2.6f;
		tmp.fontSizeMax = 3.2f;
	}

	private void HookDropdownPopup(SimpleTextDropdown dropdown)
	{
		if (dropdown == null)
		{
			return;
		}
		Button openBtn = DropdownButtonField?.GetValue(dropdown) as Button;
		if (openBtn == null || !_hookedDropdownIds.Add(openBtn.GetInstanceID()))
		{
			return;
		}
		openBtn.onClick.AddListener(delegate
		{
			if (Plugin.Runner != null)
			{
				Plugin.Runner.Run(ScaleDropdownCellsNextFrame(dropdown));
			}
		});
	}

	private IEnumerator ScaleDropdownCellsNextFrame(SimpleTextDropdown dropdown)
	{
		yield return null;
		if (dropdown == null)
		{
			yield break;
		}
		Component tableView = DropdownTableViewField?.GetValue(dropdown) as Component;
		if (tableView == null)
		{
			yield break;
		}
		TMP_Text[] cellTexts = tableView.GetComponentsInChildren<TMP_Text>(includeInactive: true);
		for (int i = 0; i < cellTexts.Length; i++)
		{
			BumpTmpFontSizeOnce(cellTexts[i], 0.4f, 3.4f, 4.2f, allowAutoSize: true, 2.6f);
		}
	}

	private void EnhanceTabSelectorTypography()
	{
		if (MainTabSelector == null)
		{
			return;
		}
		if (_tabTargetFontSize <= 0f)
		{
			PropertyInfo tscProp = typeof(TabSelector).GetProperty("TextSegmentedControl", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			object tsc = tscProp?.GetValue(MainTabSelector);
			if (tsc != null)
			{
				FieldInfo fontField = tsc.GetType().GetField("_fontSize", BindingFlags.Instance | BindingFlags.NonPublic);
				if (fontField != null)
				{
					object rawVal = fontField.GetValue(tsc);
					float cur = (rawVal is float f && f > 0.1f) ? f : 3.5f;
					_tabTargetFontSize = Mathf.Clamp(cur + 0.4f, 3.6f, 4.4f);
					fontField.SetValue(tsc, _tabTargetFontSize);
				}
			}
		}
		if (_tabTargetFontSize <= 0f)
		{
			_tabTargetFontSize = 3.9f;
		}
		TMP_Text[] tabTexts = ((Component)MainTabSelector).GetComponentsInChildren<TMP_Text>(includeInactive: true);
		for (int i = 0; i < tabTexts.Length; i++)
		{
			TMP_Text tmp = tabTexts[i];
			if (tmp == null)
			{
				continue;
			}
			if (tmp.enableAutoSizing)
			{
				tmp.fontSizeMax = Mathf.Max(tmp.fontSizeMax, _tabTargetFontSize);
			}
			tmp.fontSize = _tabTargetFontSize;
		}
	}

	internal void FlushPendingSettings()
	{
		try
		{
			ParserParams?.EmitEvent("apply");
			Cfg.Changed();
		}
		catch
		{
		}
	}

	internal void RefreshStatusVisibility()
	{
		try
		{
			bool hasStatus = StartStatusText != null && !string.IsNullOrEmpty(StartStatusText.text);
			if (StartStatusRow != null)
			{
				StartStatusRow.SetActive(hasStatus);
			}
		}
		catch
		{
		}
	}

	private void HandleSongDetailsReady()
	{
		ScheduleCustomCandidateCount(immediate: true);
		TriggerAllPresetCountsAsync();
	}

	private void SyncAllUiFromConfig()
	{
		_suppressUiCallbacks = true;
		try
		{
			ParserParams?.EmitEvent("sync-common");
			ParserParams?.EmitEvent("sync-custom");
			ParserParams?.EmitEvent("sync-settings");
		}
		finally
		{
			_suppressUiCallbacks = false;
		}
	}

	private void RefreshModDetectionInfo()
	{
		if (ModDetectInfoText == null)
		{
			return;
		}
		bool hasNoodle = SongCoreBridge.HasNoodleExtensions();
		bool hasMe = SongCoreBridge.HasMappingExtensions();
		string noodleLabel = hasNoodle ? "<color=#80FF80>Noodle: 検出</color>" : "<color=#BBBBBB>Noodle: 未検出</color>";
		string meLabel = hasMe ? "<color=#80FF80>ME: 検出</color>" : "<color=#BBBBBB>ME: 未検出</color>";
		ModDetectInfoText.richText = true;
		ModDetectInfoText.text = $"公式プリセット（ランキング対象外）  [{noodleLabel} / {meLabel}]";
	}

	private void RefreshRankingWebUrlText()
	{
		if (RankingWebUrlText == null)
		{
			return;
		}
		string url = (Cfg.LeaderboardWebUrl ?? string.Empty).Trim();
		if (string.IsNullOrEmpty(url))
		{
			url = DefaultLeaderboardWebUrl;
		}
		RankingWebUrlText.text = "Webランキング: " + url;
	}

	internal void RefreshPostDownloadWaitInfo(bool forceRefresh = false)
	{
		try
		{
			if (PostDownloadWaitInfoText == null)
			{
				return;
			}
			float effective = PostDownloadWaitHelper.GetEffectiveWaitSeconds(out bool isAuto, out float autoRec, out int songs, out int playlists, forceRefresh);
			PostDownloadWaitInfoText.text = isAuto
				? $"現在のDL後待機：自動安定検知（安定次第すぐ開始／上限 {effective:0.0}秒：所持 {songs:N0}曲・PL {playlists:N0}個）※所持曲は待機なし"
				: $"現在のDL後待機：手動固定 {effective:0.0}秒（自動上限推奨 {autoRec:0.0}秒：所持 {songs:N0}曲・PL {playlists:N0}個）";
		}
		catch
		{
		}
	}

	private void RefreshCustomFilterSummaries()
	{
		FilterCriteria filter = CustomFilter;
		if (GenreSummaryText != null)
		{
			if (filter.Genres == null || filter.Genres.Count == 0)
			{
				GenreSummaryText.text = "指定なし（全ジャンル）";
			}
			else
			{
				List<string> labels = new List<string>(filter.Genres.Count);
				for (int i = 0; i < filter.Genres.Count; i++)
				{
					labels.Add(GetDefinitionLabel(FilterCriteria.GenreDefinitions, filter.Genres[i]));
				}
				GenreSummaryText.text = $"{labels.Count}件: {string.Join(", ", labels)}";
			}
		}
		if (StyleSummaryText != null)
		{
			if (filter.MapStyles == null || filter.MapStyles.Count == 0)
			{
				StyleSummaryText.text = "指定なし（全スタイル）";
			}
			else
			{
				List<string> labels = new List<string>(filter.MapStyles.Count);
				for (int i = 0; i < filter.MapStyles.Count; i++)
				{
					labels.Add(GetDefinitionLabel(FilterCriteria.MapStyleDefinitions, filter.MapStyles[i]));
				}
				StyleSummaryText.text = $"{labels.Count}件: {string.Join(", ", labels)}";
			}
		}
		if (KeywordSummaryText != null)
		{
			string kw = (filter.SearchKeyword ?? string.Empty).Trim();
			KeywordSummaryText.text = string.IsNullOrEmpty(kw) ? "なし" : ("\"" + kw + "\"");
		}
	}

	private static string GetDefinitionLabel((string Slug, string Label)[] defs, string slug)
	{
		for (int i = 0; i < defs.Length; i++)
		{
			if (string.Equals(defs[i].Slug, slug, StringComparison.OrdinalIgnoreCase))
			{
				return defs[i].Label;
			}
		}
		return slug;
	}

	private void SwitchToTab(int tabIndex)
	{
		try
		{
			if (MainTabSelector == null)
			{
				return;
			}
			PropertyInfo tscProp = typeof(TabSelector).GetProperty("TextSegmentedControl", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			object tsc = tscProp?.GetValue(MainTabSelector);
			if (tsc != null)
			{
				MethodInfo selectMethod = tsc.GetType().GetMethod("SelectCellWithNumber", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[1] { typeof(int) }, null);
				selectMethod?.Invoke(tsc, new object[1] { tabIndex });
				MethodInfo tabSelectedMethod = typeof(TabSelector).GetMethod("TabSelected", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
				tabSelectedMethod?.Invoke(MainTabSelector, new object[2] { tsc, tabIndex });
			}
		}
		catch (Exception ex)
		{
			Plugin.Log?.Warn("[BeatWanko] SwitchToTab failed: " + ex.Message);
		}
	}

	#region Dropdown Options

	[UIValue("difficulty-options")]
	public List<object> DifficultyOptions => DifficultyNames.Cast<object>().ToList();

	[UIValue("characteristic-options")]
	public List<object> CharacteristicOptions => CharacteristicItems.Select((x) => (object)x.Label).ToList();

	[UIValue("ownership-options")]
	public List<object> OwnershipOptions => OwnershipItems.Select((x) => (object)x.Label).ToList();

	[UIValue("ranked-options")]
	public List<object> RankedOptions => RankedItems.Select((x) => (object)x.Label).ToList();

	[UIValue("mod-req-options")]
	public List<object> ModReqOptions => ModReqItems.Select((x) => (object)x.Label).ToList();

	[UIValue("chroma-options")]
	public List<object> ChromaOptions => ChromaItems.Select((x) => (object)x.Label).ToList();

	#endregion

	#region Common & General Settings Properties

	[UIValue("continue-on-fail")]
	public bool ContinueOnFail
	{
		get => Cfg.ContinueOnFail;
		set
		{
			if (_suppressUiCallbacks)
			{
				return;
			}
			Cfg.ContinueOnFail = value;
			Cfg.Changed();
			_suppressUiCallbacks = true;
			try
			{
				ParserParams?.EmitEvent("sync-common");
			}
			finally
			{
				_suppressUiCallbacks = false;
			}
		}
	}

	[UIValue("enable-ranking-submission")]
	public bool EnableRankingSubmission
	{
		get => Cfg.EnableRankingSubmission;
		set
		{
			if (!_suppressUiCallbacks)
			{
				Cfg.EnableRankingSubmission = value;
				Cfg.Changed();
			}
		}
	}

	[UIValue("interval-seconds")]
	public int IntervalSeconds
	{
		get => Mathf.Clamp(Mathf.RoundToInt(Cfg.IntervalSeconds), 0, 60);
		set
		{
			if (!_suppressUiCallbacks)
			{
				Cfg.IntervalSeconds = Mathf.Max(0, value);
				Cfg.Changed();
			}
		}
	}

	[UIValue("download-timeout")]
	public int DownloadTimeoutSeconds
	{
		get => Mathf.Clamp(Mathf.RoundToInt(Cfg.DownloadTimeoutSeconds), 5, 120);
		set
		{
			if (!_suppressUiCallbacks)
			{
				Cfg.DownloadTimeoutSeconds = Mathf.Max(1, value);
				Cfg.Changed();
			}
		}
	}

	[UIValue("auto-post-download-wait")]
	public bool AutoPostDownloadWait
	{
		get => Cfg.AutoPostDownloadWait;
		set
		{
			if (!_suppressUiCallbacks)
			{
				Cfg.AutoPostDownloadWait = value;
				Cfg.Changed();
				RefreshPostDownloadWaitInfo(forceRefresh: false);
			}
		}
	}

	[UIValue("post-download-wait")]
	public float PostDownloadWaitSeconds
	{
		get => Mathf.Clamp(Cfg.PostDownloadWaitSeconds, 0f, 15f);
		set
		{
			if (!_suppressUiCallbacks)
			{
				Cfg.PostDownloadWaitSeconds = Mathf.Max(0f, Mathf.Round(value * 2f) * 0.5f);
				Cfg.Changed();
				RefreshPostDownloadWaitInfo(forceRefresh: false);
			}
		}
	}

	#endregion

	#region Custom Filter Properties

	[UIValue("min-difficulty")]
	public object MinDifficulty
	{
		get => DifficultyNames[Mathf.Clamp(CustomFilter.MinDifficulty, 0, 4)];
		set
		{
			if (_suppressUiCallbacks)
			{
				return;
			}
			int idx = Array.IndexOf(DifficultyNames, value as string);
			if (idx >= 0)
			{
				CustomFilter.MinDifficulty = idx;
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("max-difficulty")]
	public object MaxDifficulty
	{
		get => DifficultyNames[Mathf.Clamp(CustomFilter.MaxDifficulty, 0, 4)];
		set
		{
			if (_suppressUiCallbacks)
			{
				return;
			}
			int idx = Array.IndexOf(DifficultyNames, value as string);
			if (idx >= 0)
			{
				CustomFilter.MaxDifficulty = idx;
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("characteristic-filter")]
	public object CharacteristicFilterValue
	{
		get => GetItemLabel(CharacteristicItems, CustomFilter.CharacteristicFilter);
		set
		{
			if (!_suppressUiCallbacks && TryFindItemValue(CharacteristicItems, value as string, out CharacteristicFilter parsed))
			{
				CustomFilter.CharacteristicFilter = parsed;
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("ownership-filter")]
	public object OwnershipFilterValue
	{
		get => GetItemLabel(OwnershipItems, CustomFilter.OwnershipFilter);
		set
		{
			if (!_suppressUiCallbacks && TryFindItemValue(OwnershipItems, value as string, out OwnershipFilter parsed))
			{
				CustomFilter.OwnershipFilter = parsed;
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("min-nps")]
	public float MinNps
	{
		get => Mathf.Clamp(CustomFilter.MinNps, 0f, 20f);
		set
		{
			if (!_suppressUiCallbacks)
			{
				CustomFilter.MinNps = Mathf.Max(0f, Mathf.Round(value * 10f) * 0.1f);
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("max-nps")]
	public float MaxNps
	{
		get => Mathf.Clamp(CustomFilter.MaxNps, 0f, 20f);
		set
		{
			if (!_suppressUiCallbacks)
			{
				CustomFilter.MaxNps = Mathf.Max(0f, Mathf.Round(value * 10f) * 0.1f);
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("min-length")]
	public int MinLengthSeconds
	{
		get => Mathf.Clamp(CustomFilter.MinLengthSeconds, 0, 900);
		set
		{
			if (!_suppressUiCallbacks)
			{
				CustomFilter.MinLengthSeconds = Mathf.Max(0, value);
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("max-length")]
	public int MaxLengthSeconds
	{
		get => Mathf.Clamp(CustomFilter.MaxLengthSeconds, 0, 900);
		set
		{
			if (!_suppressUiCallbacks)
			{
				CustomFilter.MaxLengthSeconds = Mathf.Max(0, value);
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("min-bpm")]
	public float MinBpm
	{
		get => Mathf.Clamp(CustomFilter.MinBpm, 0f, 400f);
		set
		{
			if (!_suppressUiCallbacks)
			{
				CustomFilter.MinBpm = Mathf.Max(0f, Mathf.Round(value));
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("max-bpm")]
	public float MaxBpm
	{
		get => Mathf.Clamp(CustomFilter.MaxBpm, 0f, 400f);
		set
		{
			if (!_suppressUiCallbacks)
			{
				CustomFilter.MaxBpm = Mathf.Max(0f, Mathf.Round(value));
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("min-njs")]
	public float MinNjs
	{
		get => Mathf.Clamp(CustomFilter.MinNjs, 0f, 30f);
		set
		{
			if (!_suppressUiCallbacks)
			{
				CustomFilter.MinNjs = Mathf.Max(0f, Mathf.Round(value * 10f) * 0.1f);
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("max-njs")]
	public float MaxNjs
	{
		get => Mathf.Clamp(CustomFilter.MaxNjs, 0f, 30f);
		set
		{
			if (!_suppressUiCallbacks)
			{
				CustomFilter.MaxNjs = Mathf.Max(0f, Mathf.Round(value * 10f) * 0.1f);
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("ranked-filter")]
	public object RankedFilterValue
	{
		get => GetItemLabel(RankedItems, CustomFilter.RankedFilter);
		set
		{
			if (!_suppressUiCallbacks && TryFindItemValue(RankedItems, value as string, out RankedFilter parsed))
			{
				CustomFilter.RankedFilter = parsed;
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("min-ss-stars")]
	public float MinScoreSaberStars
	{
		get => Mathf.Clamp(CustomFilter.MinScoreSaberStars, 0f, 15f);
		set
		{
			if (!_suppressUiCallbacks)
			{
				CustomFilter.MinScoreSaberStars = Mathf.Max(0f, Mathf.Round(value * 10f) * 0.1f);
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("max-ss-stars")]
	public float MaxScoreSaberStars
	{
		get => Mathf.Clamp(CustomFilter.MaxScoreSaberStars, 0f, 15f);
		set
		{
			if (!_suppressUiCallbacks)
			{
				CustomFilter.MaxScoreSaberStars = Mathf.Max(0f, Mathf.Round(value * 10f) * 0.1f);
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("min-bl-stars")]
	public float MinBeatLeaderStars
	{
		get => Mathf.Clamp(CustomFilter.MinBeatLeaderStars, 0f, 15f);
		set
		{
			if (!_suppressUiCallbacks)
			{
				CustomFilter.MinBeatLeaderStars = Mathf.Max(0f, Mathf.Round(value * 10f) * 0.1f);
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("max-bl-stars")]
	public float MaxBeatLeaderStars
	{
		get => Mathf.Clamp(CustomFilter.MaxBeatLeaderStars, 0f, 15f);
		set
		{
			if (!_suppressUiCallbacks)
			{
				CustomFilter.MaxBeatLeaderStars = Mathf.Max(0f, Mathf.Round(value * 10f) * 0.1f);
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("min-rating")]
	public float MinRatingPercent
	{
		get => Mathf.Clamp(CustomFilter.MinRatingPercent, 0f, 100f);
		set
		{
			if (!_suppressUiCallbacks)
			{
				CustomFilter.MinRatingPercent = Mathf.Clamp(Mathf.Round(value * 10f) * 0.1f, 0f, 100f);
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("max-rating")]
	public float MaxRatingPercent
	{
		get => Mathf.Clamp(CustomFilter.MaxRatingPercent, 0f, 100f);
		set
		{
			if (!_suppressUiCallbacks)
			{
				CustomFilter.MaxRatingPercent = Mathf.Clamp(Mathf.Round(value * 10f) * 0.1f, 0f, 100f);
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("min-upvotes")]
	public int MinUpvotes
	{
		get => Mathf.Clamp(CustomFilter.MinUpvotes, 0, 500);
		set
		{
			if (!_suppressUiCallbacks)
			{
				CustomFilter.MinUpvotes = Mathf.Max(0, value);
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("min-upload-year")]
	public int MinUploadYearSlider
	{
		get
		{
			int y = CustomFilter.MinUploadYear;
			if (y <= 0)
			{
				return YearUnlimitedSliderValue;
			}
			return Mathf.Clamp(y, MinUploadYearFloor, MaxUploadYearCeiling);
		}
		set
		{
			if (_suppressUiCallbacks)
			{
				return;
			}
			CustomFilter.MinUploadYear = (value <= YearUnlimitedSliderValue) ? 0 : Mathf.Clamp(value, MinUploadYearFloor, DateTime.UtcNow.Year);
			OnCustomFilterMutated();
		}
	}

	[UIValue("curated-only")]
	public bool CuratedOnly
	{
		get => CustomFilter.CuratedOnly;
		set
		{
			if (!_suppressUiCallbacks)
			{
				CustomFilter.CuratedOnly = value;
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("verified-mapper-only")]
	public bool VerifiedMapperOnly
	{
		get => CustomFilter.VerifiedMapperOnly;
		set
		{
			if (!_suppressUiCallbacks)
			{
				CustomFilter.VerifiedMapperOnly = value;
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("exclude-ai-maps")]
	public bool ExcludeAiMaps
	{
		get => CustomFilter.ExcludeAiMaps;
		set
		{
			if (!_suppressUiCallbacks)
			{
				CustomFilter.ExcludeAiMaps = value;
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("noodle-mod-filter")]
	public object NoodleModFilterValue
	{
		get => GetItemLabel(ModReqItems, CustomFilter.NoodleModFilter);
		set
		{
			if (!_suppressUiCallbacks && TryFindItemValue(ModReqItems, value as string, out ModRequirementFilter parsed))
			{
				CustomFilter.NoodleModFilter = parsed;
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("mapping-ext-mod-filter")]
	public object MappingExtModFilterValue
	{
		get => GetItemLabel(ModReqItems, CustomFilter.MappingExtModFilter);
		set
		{
			if (!_suppressUiCallbacks && TryFindItemValue(ModReqItems, value as string, out ModRequirementFilter parsed))
			{
				CustomFilter.MappingExtModFilter = parsed;
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("chroma-mod-filter")]
	public object ChromaModFilterValue
	{
		get => GetItemLabel(ChromaItems, CustomFilter.ChromaModFilter);
		set
		{
			if (!_suppressUiCallbacks && TryFindItemValue(ChromaItems, value as string, out ChromaFilter parsed))
			{
				CustomFilter.ChromaModFilter = parsed;
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("enable-japanese-title-rescue")]
	public bool EnableJapaneseTitleRescue
	{
		get => CustomFilter.EnableJapaneseTitleRescue;
		set
		{
			if (!_suppressUiCallbacks)
			{
				CustomFilter.EnableJapaneseTitleRescue = value;
				OnCustomFilterMutated();
			}
		}
	}

	[UIValue("keyboard-text")]
	public string KeyboardText
	{
		get => _keyboardText;
		set => _keyboardText = value ?? string.Empty;
	}

	private void OnCustomFilterMutated()
	{
		Cfg.Changed();
		ScheduleCustomCandidateCount(immediate: false);
	}

	private static string GetItemLabel<T>((T Value, string Label)[] items, T val)
	{
		for (int i = 0; i < items.Length; i++)
		{
			if (EqualityComparer<T>.Default.Equals(items[i].Value, val))
			{
				return items[i].Label;
			}
		}
		return items[0].Label;
	}

	private static bool TryFindItemValue<T>((T Value, string Label)[] items, string label, out T value)
	{
		for (int i = 0; i < items.Length; i++)
		{
			if (string.Equals(items[i].Label, label, StringComparison.Ordinal))
			{
				value = items[i].Value;
				return true;
			}
		}
		value = default;
		return false;
	}

	#endregion

	#region Slider Formatters

	[UIAction("fmt-nps-min")]
	public string FormatMinNps(float val) => FormatUnlimitedFloat(CustomFilter.MinNps > 20f ? CustomFilter.MinNps : val, "0.0", "");

	[UIAction("fmt-nps-max")]
	public string FormatMaxNps(float val) => FormatUnlimitedFloat(CustomFilter.MaxNps > 20f ? CustomFilter.MaxNps : val, "0.0", "");

	[UIAction("fmt-len-min")]
	public string FormatMinLength(int val) => FormatUnlimitedInt(CustomFilter.MinLengthSeconds > 900 ? CustomFilter.MinLengthSeconds : val, "秒");

	[UIAction("fmt-len-max")]
	public string FormatMaxLength(int val) => FormatUnlimitedInt(CustomFilter.MaxLengthSeconds > 900 ? CustomFilter.MaxLengthSeconds : val, "秒");

	[UIAction("fmt-bpm-min")]
	public string FormatMinBpm(float val) => FormatUnlimitedFloat(CustomFilter.MinBpm > 400f ? CustomFilter.MinBpm : val, "0", "");

	[UIAction("fmt-bpm-max")]
	public string FormatMaxBpm(float val) => FormatUnlimitedFloat(CustomFilter.MaxBpm > 400f ? CustomFilter.MaxBpm : val, "0", "");

	[UIAction("fmt-njs-min")]
	public string FormatMinNjs(float val) => FormatUnlimitedFloat(CustomFilter.MinNjs > 30f ? CustomFilter.MinNjs : val, "0.#", "");

	[UIAction("fmt-njs-max")]
	public string FormatMaxNjs(float val) => FormatUnlimitedFloat(CustomFilter.MaxNjs > 30f ? CustomFilter.MaxNjs : val, "0.#", "");

	[UIAction("fmt-star-min-ss")]
	public string FormatMinSsStars(float val) => FormatUnlimitedFloat(CustomFilter.MinScoreSaberStars > 15f ? CustomFilter.MinScoreSaberStars : val, "0.#", "★");

	[UIAction("fmt-star-max-ss")]
	public string FormatMaxSsStars(float val) => FormatUnlimitedFloat(CustomFilter.MaxScoreSaberStars > 15f ? CustomFilter.MaxScoreSaberStars : val, "0.#", "★");

	[UIAction("fmt-star-min-bl")]
	public string FormatMinBlStars(float val) => FormatUnlimitedFloat(CustomFilter.MinBeatLeaderStars > 15f ? CustomFilter.MinBeatLeaderStars : val, "0.#", "★");

	[UIAction("fmt-star-max-bl")]
	public string FormatMaxBlStars(float val) => FormatUnlimitedFloat(CustomFilter.MaxBeatLeaderStars > 15f ? CustomFilter.MaxBeatLeaderStars : val, "0.#", "★");

	[UIAction("fmt-pct-min")]
	public string FormatMinPct(float val) => FormatUnlimitedFloat(val, "0.#", "%");

	[UIAction("fmt-pct-max")]
	public string FormatMaxPct(float val) => FormatUnlimitedFloat(val, "0.#", "%");

	[UIAction("fmt-upvotes")]
	public string FormatUpvotes(int val)
	{
		int v = CustomFilter.MinUpvotes > 500 ? CustomFilter.MinUpvotes : val;
		return v <= 0 ? "制限なし" : $"{v}以上";
	}

	[UIAction("fmt-year")]
	public string FormatUploadYear(int val)
	{
		int actual = CustomFilter.MinUploadYear;
		int shown = (actual > MaxUploadYearCeiling) ? actual : val;
		if (actual == 0 && shown <= YearUnlimitedSliderValue)
		{
			return "制限なし";
		}
		return (shown <= YearUnlimitedSliderValue) ? "制限なし" : $"{shown}年以降";
	}

	[UIAction("fmt-sec-int")]
	public string FormatSecondsInt(int val)
	{
		return $"{val}秒";
	}

	[UIAction("fmt-sec-dec")]
	public string FormatSecondsDec(float val)
	{
		return $"{val:0.0}秒";
	}

	private static string FormatUnlimitedFloat(float val, string fmt, string unit)
	{
		if (val <= 0f)
		{
			return "制限なし";
		}
		return val.ToString(fmt, CultureInfo.InvariantCulture) + unit;
	}

	private static string FormatUnlimitedInt(int val, string unit)
	{
		if (val <= 0)
		{
			return "制限なし";
		}
		return val.ToString(CultureInfo.InvariantCulture) + unit;
	}

	#endregion

	#region VR Keyboard Direct Input

	[UIAction("edit-min-nps")]
	public void OnEditMinNps() => OpenKeyboard(KeyboardTarget.MinNps, CustomFilter.MinNps.ToString("0.##", CultureInfo.InvariantCulture));

	[UIAction("edit-max-nps")]
	public void OnEditMaxNps() => OpenKeyboard(KeyboardTarget.MaxNps, CustomFilter.MaxNps.ToString("0.##", CultureInfo.InvariantCulture));

	[UIAction("edit-min-length")]
	public void OnEditMinLength() => OpenKeyboard(KeyboardTarget.MinLength, CustomFilter.MinLengthSeconds.ToString(CultureInfo.InvariantCulture));

	[UIAction("edit-max-length")]
	public void OnEditMaxLength() => OpenKeyboard(KeyboardTarget.MaxLength, CustomFilter.MaxLengthSeconds.ToString(CultureInfo.InvariantCulture));

	[UIAction("edit-min-bpm")]
	public void OnEditMinBpm() => OpenKeyboard(KeyboardTarget.MinBpm, CustomFilter.MinBpm.ToString("0.##", CultureInfo.InvariantCulture));

	[UIAction("edit-max-bpm")]
	public void OnEditMaxBpm() => OpenKeyboard(KeyboardTarget.MaxBpm, CustomFilter.MaxBpm.ToString("0.##", CultureInfo.InvariantCulture));

	[UIAction("edit-min-njs")]
	public void OnEditMinNjs() => OpenKeyboard(KeyboardTarget.MinNjs, CustomFilter.MinNjs.ToString("0.##", CultureInfo.InvariantCulture));

	[UIAction("edit-max-njs")]
	public void OnEditMaxNjs() => OpenKeyboard(KeyboardTarget.MaxNjs, CustomFilter.MaxNjs.ToString("0.##", CultureInfo.InvariantCulture));

	[UIAction("edit-min-ss-stars")]
	public void OnEditMinSsStars() => OpenKeyboard(KeyboardTarget.MinSsStars, CustomFilter.MinScoreSaberStars.ToString("0.##", CultureInfo.InvariantCulture));

	[UIAction("edit-max-ss-stars")]
	public void OnEditMaxSsStars() => OpenKeyboard(KeyboardTarget.MaxSsStars, CustomFilter.MaxScoreSaberStars.ToString("0.##", CultureInfo.InvariantCulture));

	[UIAction("edit-min-bl-stars")]
	public void OnEditMinBlStars() => OpenKeyboard(KeyboardTarget.MinBlStars, CustomFilter.MinBeatLeaderStars.ToString("0.##", CultureInfo.InvariantCulture));

	[UIAction("edit-max-bl-stars")]
	public void OnEditMaxBlStars() => OpenKeyboard(KeyboardTarget.MaxBlStars, CustomFilter.MaxBeatLeaderStars.ToString("0.##", CultureInfo.InvariantCulture));

	[UIAction("edit-min-rating")]
	public void OnEditMinRating() => OpenKeyboard(KeyboardTarget.MinRating, CustomFilter.MinRatingPercent.ToString("0.##", CultureInfo.InvariantCulture));

	[UIAction("edit-max-rating")]
	public void OnEditMaxRating() => OpenKeyboard(KeyboardTarget.MaxRating, CustomFilter.MaxRatingPercent.ToString("0.##", CultureInfo.InvariantCulture));

	[UIAction("edit-min-upvotes")]
	public void OnEditMinUpvotes() => OpenKeyboard(KeyboardTarget.MinUpvotes, CustomFilter.MinUpvotes.ToString(CultureInfo.InvariantCulture));

	[UIAction("edit-min-upload-year")]
	public void OnEditMinUploadYear() => OpenKeyboard(KeyboardTarget.MinUploadYear, CustomFilter.MinUploadYear.ToString(CultureInfo.InvariantCulture));

	[UIAction("edit-search-keyword")]
	public void OnEditSearchKeyword() => OpenKeyboard(KeyboardTarget.SearchKeyword, CustomFilter.SearchKeyword ?? string.Empty);

	[UIAction("clear-search-keyword")]
	public void OnClearSearchKeyword()
	{
		CustomFilter.SearchKeyword = string.Empty;
		RefreshCustomFilterSummaries();
		OnCustomFilterMutated();
	}

	[UIAction("edit-interval-seconds")]
	public void OnEditIntervalSeconds() => OpenKeyboard(KeyboardTarget.IntervalSeconds, Mathf.RoundToInt(Cfg.IntervalSeconds).ToString(CultureInfo.InvariantCulture));

	[UIAction("edit-download-timeout")]
	public void OnEditDownloadTimeout() => OpenKeyboard(KeyboardTarget.DownloadTimeout, Mathf.RoundToInt(Cfg.DownloadTimeoutSeconds).ToString(CultureInfo.InvariantCulture));

	[UIAction("edit-post-download-wait")]
	public void OnEditPostDownloadWait() => OpenKeyboard(KeyboardTarget.PostDownloadWait, Cfg.PostDownloadWaitSeconds.ToString("0.#", CultureInfo.InvariantCulture));

	[UIAction("save-preset-prompt")]
	public void OnSavePresetPrompt() => OpenKeyboard(KeyboardTarget.SavePresetName, string.Empty);

	private void OpenKeyboard(KeyboardTarget target, string initialText)
	{
		_activeKeyboardTarget = target;
		_keyboardText = initialText ?? string.Empty;
		try
		{
			ParserParams?.EmitEvent("show-keyboard");
			SharedKeyboard?.SetText(_keyboardText);
		}
		catch (Exception ex)
		{
			Plugin.Log?.Warn("[BeatWanko] OpenKeyboard failed: " + ex.Message);
		}
	}

	[UIAction("on-keyboard-enter")]
	public void OnKeyboardEnter(string text)
	{
		KeyboardTarget target = _activeKeyboardTarget;
		_activeKeyboardTarget = KeyboardTarget.None;
		string raw = (text ?? string.Empty).Trim();

		if (target == KeyboardTarget.None)
		{
			return;
		}
		if (target == KeyboardTarget.SavePresetName)
		{
			HandleSavePresetNameEntered(raw);
			return;
		}
		if (target == KeyboardTarget.SearchKeyword)
		{
			CustomFilter.SearchKeyword = raw;
			RefreshCustomFilterSummaries();
			OnCustomFilterMutated();
			return;
		}

		bool customChanged = false;
		bool settingsChanged = false;

		switch (target)
		{
		case KeyboardTarget.MinNps:
			if (TryParseNonNegFloat(raw, 0f, 100f, out float minNps))
			{
				CustomFilter.MinNps = minNps;
				customChanged = true;
			}
			break;
		case KeyboardTarget.MaxNps:
			if (TryParseNonNegFloat(raw, 0f, 100f, out float maxNps))
			{
				CustomFilter.MaxNps = maxNps;
				customChanged = true;
			}
			break;
		case KeyboardTarget.MinLength:
			if (TryParseIntClamped(raw, 0, 7200, out int minLen))
			{
				CustomFilter.MinLengthSeconds = minLen;
				customChanged = true;
			}
			break;
		case KeyboardTarget.MaxLength:
			if (TryParseIntClamped(raw, 0, 7200, out int maxLen))
			{
				CustomFilter.MaxLengthSeconds = maxLen;
				customChanged = true;
			}
			break;
		case KeyboardTarget.MinBpm:
			if (TryParseNonNegFloat(raw, 0f, 2000f, out float minBpm))
			{
				CustomFilter.MinBpm = minBpm;
				customChanged = true;
			}
			break;
		case KeyboardTarget.MaxBpm:
			if (TryParseNonNegFloat(raw, 0f, 2000f, out float maxBpm))
			{
				CustomFilter.MaxBpm = maxBpm;
				customChanged = true;
			}
			break;
		case KeyboardTarget.MinNjs:
			if (TryParseNonNegFloat(raw, 0f, 100f, out float minNjs))
			{
				CustomFilter.MinNjs = minNjs;
				customChanged = true;
			}
			break;
		case KeyboardTarget.MaxNjs:
			if (TryParseNonNegFloat(raw, 0f, 100f, out float maxNjs))
			{
				CustomFilter.MaxNjs = maxNjs;
				customChanged = true;
			}
			break;
		case KeyboardTarget.MinSsStars:
			if (TryParseNonNegFloat(raw, 0f, 30f, out float minSs))
			{
				CustomFilter.MinScoreSaberStars = minSs;
				customChanged = true;
			}
			break;
		case KeyboardTarget.MaxSsStars:
			if (TryParseNonNegFloat(raw, 0f, 30f, out float maxSs))
			{
				CustomFilter.MaxScoreSaberStars = maxSs;
				customChanged = true;
			}
			break;
		case KeyboardTarget.MinBlStars:
			if (TryParseNonNegFloat(raw, 0f, 30f, out float minBl))
			{
				CustomFilter.MinBeatLeaderStars = minBl;
				customChanged = true;
			}
			break;
		case KeyboardTarget.MaxBlStars:
			if (TryParseNonNegFloat(raw, 0f, 30f, out float maxBl))
			{
				CustomFilter.MaxBeatLeaderStars = maxBl;
				customChanged = true;
			}
			break;
		case KeyboardTarget.MinRating:
			if (TryParseNonNegFloat(raw, 0f, 100f, out float minRating))
			{
				CustomFilter.MinRatingPercent = minRating;
				customChanged = true;
			}
			break;
		case KeyboardTarget.MaxRating:
			if (TryParseNonNegFloat(raw, 0f, 100f, out float maxRating))
			{
				CustomFilter.MaxRatingPercent = maxRating;
				customChanged = true;
			}
			break;
		case KeyboardTarget.MinUpvotes:
			if (TryParseIntClamped(raw, 0, 1000000, out int minUpvotes))
			{
				CustomFilter.MinUpvotes = minUpvotes;
				customChanged = true;
			}
			break;
		case KeyboardTarget.MinUploadYear:
			if (TryParseIntClamped(raw, 0, DateTime.UtcNow.Year, out int year))
			{
				CustomFilter.MinUploadYear = (year <= 0) ? 0 : Math.Max(MinUploadYearFloor, year);
				customChanged = true;
			}
			break;
		case KeyboardTarget.IntervalSeconds:
			if (TryParseIntClamped(raw, 0, 60, out int interval))
			{
				Cfg.IntervalSeconds = interval;
				settingsChanged = true;
			}
			break;
		case KeyboardTarget.DownloadTimeout:
			if (TryParseIntClamped(raw, 5, 120, out int timeout))
			{
				Cfg.DownloadTimeoutSeconds = timeout;
				settingsChanged = true;
			}
			break;
		case KeyboardTarget.PostDownloadWait:
			if (TryParseNonNegFloat(raw, 0f, 15f, out float waitSec))
			{
				Cfg.PostDownloadWaitSeconds = Mathf.Round(waitSec * 2f) * 0.5f;
				settingsChanged = true;
			}
			break;
		}

		if (customChanged)
		{
			SyncAllUiFromConfig();
			OnCustomFilterMutated();
		}
		else if (settingsChanged)
		{
			Cfg.Changed();
			SyncAllUiFromConfig();
			RefreshPostDownloadWaitInfo(forceRefresh: false);
		}
		else
		{
			WankoUI.SetStartStatusText("数値の形式が正しくないため、変更せず元の値を維持しました");
		}
	}

	private static bool TryParseNonNegFloat(string raw, float min, float max, out float result)
	{
		if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed)
			|| float.TryParse(raw, NumberStyles.Float, CultureInfo.CurrentCulture, out parsed))
		{
			if (float.IsNaN(parsed) || float.IsInfinity(parsed))
			{
				result = 0f;
				return false;
			}
			result = Mathf.Clamp(parsed, min, max);
			return true;
		}
		result = 0f;
		return false;
	}

	private static bool TryParseIntClamped(string raw, int min, int max, out int result)
	{
		if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
			|| int.TryParse(raw, NumberStyles.Integer, CultureInfo.CurrentCulture, out parsed))
		{
			result = Math.Max(min, Math.Min(max, parsed));
			return true;
		}
		result = 0;
		return false;
	}

	#endregion

	#region Genre & MapStyle Modals

	private static void BuildTagGrid(VerticalLayoutGroup container, (string Slug, string Label)[] defs, Dictionary<string, TagToggleCellHost> cellMap, Action<string> onClick)
	{
		if (container == null || cellMap.Count > 0)
		{
			return;
		}
		const int columns = 4;
		for (int i = 0; i < defs.Length; i += columns)
		{
			GameObject rowGo = new GameObject("TagRow_" + i, typeof(RectTransform));
			rowGo.transform.SetParent(((Component)container).transform, worldPositionStays: false);
			HorizontalLayoutGroup hlg = rowGo.AddComponent<HorizontalLayoutGroup>();
			hlg.spacing = 1.2f;
			hlg.childControlWidth = true;
			hlg.childControlHeight = true;
			hlg.childForceExpandWidth = false;
			hlg.childForceExpandHeight = false;
			hlg.childAlignment = TextAnchor.MiddleCenter;
			LayoutElement rowLe = rowGo.AddComponent<LayoutElement>();
			rowLe.minHeight = 6.6f;
			rowLe.preferredHeight = 6.6f;
			rowLe.flexibleHeight = 0f;

			for (int c = 0; c < columns && (i + c) < defs.Length; c++)
			{
				var def = defs[i + c];
				TagToggleCellHost cell = new TagToggleCellHost
				{
					Slug = def.Slug,
					Label = def.Label,
					OnClicked = onClick
				};
				ZenjectSingleton<BSMLParser>.Instance.Parse(TagButtonTemplateBsml, rowGo, cell);
				cellMap[def.Slug] = cell;
			}
		}
	}

	[UIAction("open-genre-modal")]
	public void OnOpenGenreModal()
	{
		RefreshTagGridVisuals(_genreCells, CustomFilter.Genres);
		ParserParams?.EmitEvent("show-genre-modal");
	}

	[UIAction("close-genre-modal")]
	public void OnCloseGenreModal()
	{
		ParserParams?.EmitEvent("hide-genre-modal");
	}

	[UIAction("clear-genres")]
	public void OnClearGenres()
	{
		CustomFilter.Genres.Clear();
		RefreshTagGridVisuals(_genreCells, CustomFilter.Genres);
		RefreshCustomFilterSummaries();
		OnCustomFilterMutated();
	}

	[UIAction("open-style-modal")]
	public void OnOpenStyleModal()
	{
		RefreshTagGridVisuals(_styleCells, CustomFilter.MapStyles);
		ParserParams?.EmitEvent("show-style-modal");
	}

	[UIAction("close-style-modal")]
	public void OnCloseStyleModal()
	{
		ParserParams?.EmitEvent("hide-style-modal");
	}

	[UIAction("clear-styles")]
	public void OnClearStyles()
	{
		CustomFilter.MapStyles.Clear();
		RefreshTagGridVisuals(_styleCells, CustomFilter.MapStyles);
		RefreshCustomFilterSummaries();
		OnCustomFilterMutated();
	}

	private void OnGenreCellClicked(string slug)
	{
		ToggleSlugInList(CustomFilter.Genres, slug);
		RefreshTagGridVisuals(_genreCells, CustomFilter.Genres);
		RefreshCustomFilterSummaries();
		OnCustomFilterMutated();
	}

	private void OnStyleCellClicked(string slug)
	{
		ToggleSlugInList(CustomFilter.MapStyles, slug);
		RefreshTagGridVisuals(_styleCells, CustomFilter.MapStyles);
		RefreshCustomFilterSummaries();
		OnCustomFilterMutated();
	}

	private static void ToggleSlugInList(List<string> list, string slug)
	{
		int existing = list.FindIndex((string s) => string.Equals(s, slug, StringComparison.OrdinalIgnoreCase));
		if (existing >= 0)
		{
			list.RemoveAt(existing);
		}
		else
		{
			list.Add(slug);
		}
	}

	private static void RefreshTagGridVisuals(Dictionary<string, TagToggleCellHost> cells, List<string> selected)
	{
		foreach (KeyValuePair<string, TagToggleCellHost> kv in cells)
		{
			TagToggleCellHost cell = kv.Value;
			if (cell?.Button == null)
			{
				continue;
			}
			bool isSelected = selected != null && selected.Any((string s) => string.Equals(s, cell.Slug, StringComparison.OrdinalIgnoreCase));
			TMP_Text tmp = cell.Button.GetComponentInChildren<TMP_Text>(includeInactive: true);
			if (tmp != null)
			{
				tmp.richText = true;
				tmp.enableWordWrapping = false;
				tmp.enableAutoSizing = true;
				tmp.fontSizeMin = 2.4f;
				tmp.fontSizeMax = 3.0f;
				tmp.overflowMode = TextOverflowModes.Ellipsis;
				tmp.text = isSelected ? $"<color=#7CFF9B>✓ {cell.Label}</color>" : cell.Label;
			}
		}
	}

	#endregion

	#region Confirm Modal & My Presets Management

	private void ShowConfirmModal(string title, string message, string okLabel, Action onConfirm)
	{
		_pendingConfirmAction = onConfirm;
		if (ConfirmTitleText != null)
		{
			ConfirmTitleText.text = title ?? "確認";
		}
		if (ConfirmMessageText != null)
		{
			ConfirmMessageText.text = message ?? string.Empty;
		}
		if (ConfirmOkButton != null)
		{
			TMP_Text tmp = ConfirmOkButton.GetComponentInChildren<TMP_Text>(includeInactive: true);
			if (tmp != null)
			{
				tmp.text = okLabel ?? "実行";
			}
		}
		ParserParams?.EmitEvent("show-confirm-modal");
	}

	[UIAction("confirm-modal-ok")]
	public void OnConfirmModalOk()
	{
		Action action = _pendingConfirmAction;
		_pendingConfirmAction = null;
		ParserParams?.EmitEvent("hide-confirm-modal");
		action?.Invoke();
	}

	[UIAction("confirm-modal-cancel")]
	public void OnConfirmModalCancel()
	{
		_pendingConfirmAction = null;
		ParserParams?.EmitEvent("hide-confirm-modal");
	}

	private void HandleSavePresetNameEntered(string name)
	{
		if (string.IsNullOrWhiteSpace(name))
		{
			WankoUI.SetStartStatusText("プリセット名が空のため保存をキャンセルしました");
			return;
		}
		string trimmed = name.Trim();
		List<SavedPreset> list = Cfg.SavedPresets ?? (Cfg.SavedPresets = new List<SavedPreset>());
		SavedPreset existing = list.FirstOrDefault((SavedPreset p) => p != null && string.Equals((p.Name ?? string.Empty).Trim(), trimmed, StringComparison.OrdinalIgnoreCase));
		if (existing != null)
		{
			ShowConfirmModal(
				"同名のプリセットが存在します",
				$"『{trimmed}』は既に保存されています。\n現在のカスタム条件で上書きしますか？",
				"上書き保存",
				delegate
				{
					existing.Name = trimmed;
					existing.Filter = CustomFilter.Clone();
					PersistSavedPresetsAndRefresh($"マイプリセット『{trimmed}』を上書き保存しました");
				});
			return;
		}

		SavedPreset created = new SavedPreset
		{
			Id = Guid.NewGuid().ToString("N"),
			Name = trimmed,
			Filter = CustomFilter.Clone()
		};
		list.Add(created);
		PersistSavedPresetsAndRefresh($"マイプリセット『{trimmed}』を保存しました");
	}

	private void PersistSavedPresetsAndRefresh(string statusMessage)
	{
		Cfg.Changed();
		RebuildMyPresetsList();
		TriggerAllPresetCountsAsync();
		if (!string.IsNullOrEmpty(statusMessage))
		{
			WankoUI.SetStartStatusText(statusMessage);
		}
	}

	private SavedPreset FindSavedPreset(string presetId)
	{
		if (string.IsNullOrEmpty(presetId) || Cfg.SavedPresets == null)
		{
			return null;
		}
		return Cfg.SavedPresets.FirstOrDefault((SavedPreset p) => p != null && string.Equals(p.Id, presetId, StringComparison.Ordinal));
	}

	private void StartSavedPreset(string presetId)
	{
		SavedPreset preset = FindSavedPreset(presetId);
		if (preset == null)
		{
			return;
		}
		FlushPendingSettings();
		Session.StartChallengeFromMenu(ChallengeMode.Preset, preset.Filter, preset.Name);
	}

	private void LoadSavedPreset(string presetId)
	{
		SavedPreset preset = FindSavedPreset(presetId);
		if (preset == null)
		{
			return;
		}
		CustomFilter.CopyFrom(preset.Filter);
		Cfg.Changed();
		SyncAllUiFromConfig();
		RefreshCustomFilterSummaries();
		ScheduleCustomCandidateCount(immediate: true);
		SwitchToTab(2);
		WankoUI.SetStartStatusText($"マイプリセット『{preset.Name}』をカスタムへ読み込みました");
	}

	private void PromptDeleteSavedPreset(string presetId)
	{
		SavedPreset preset = FindSavedPreset(presetId);
		if (preset == null)
		{
			return;
		}
		ShowConfirmModal(
			"マイプリセット削除",
			$"『{preset.Name}』を削除しますか？\n（この操作は元に戻せません）",
			"削除する",
			delegate
			{
				Cfg.SavedPresets?.RemoveAll((SavedPreset p) => p == null || string.Equals(p.Id, presetId, StringComparison.Ordinal));
				_savedCounts.Remove(presetId);
				PersistSavedPresetsAndRefresh($"マイプリセット『{preset.Name}』を削除しました");
			});
	}

	private void RebuildMyPresetsList()
	{
		if (MyPresetsContainer == null)
		{
			return;
		}
		List<SavedPreset> presets = Cfg.SavedPresets ?? new List<SavedPreset>();
		if (MyPresetsHeaderText != null)
		{
			MyPresetsHeaderText.text = $"マイプリセット（{presets.Count}件）";
		}
		if (MyPresetsEmptyText != null)
		{
			MyPresetsEmptyText.gameObject.SetActive(presets.Count == 0);
		}
		EnsurePresetRowPool(presets.Count);
		for (int i = 0; i < _presetRows.Count; i++)
		{
			PresetRowHost row = _presetRows[i];
			if (row == null)
			{
				continue;
			}
			if (i < presets.Count && presets[i] != null)
			{
				SavedPreset p = presets[i];
				row.PresetId = p.Id;
				if (row.Root != null)
				{
					row.Root.gameObject.SetActive(value: true);
				}
				if (row.NameText != null)
				{
					row.NameText.text = string.IsNullOrWhiteSpace(p.Name) ? "(無題)" : p.Name;
				}
				if (row.CountText != null)
				{
					if (!SongDetailsBridge.DataReady)
					{
						row.CountText.text = "読込中…";
					}
					else if (_savedCounts.TryGetValue(p.Id, out int c) && c >= 0)
					{
						row.CountText.text = $"{c:N0}曲";
					}
					else
					{
						row.CountText.text = "集計中…";
					}
				}
			}
			else
			{
				row.PresetId = null;
				if (row.Root != null)
				{
					row.Root.gameObject.SetActive(value: false);
				}
			}
		}
		RefreshPresetScrollLayout();
	}

	private void EnsurePresetRowPool(int requiredCount)
	{
		while (_presetRows.Count < requiredCount)
		{
			PresetRowHost row = new PresetRowHost { Owner = this };
			ZenjectSingleton<BSMLParser>.Instance.Parse(PresetRowTemplateBsml, ((Component)MyPresetsContainer).gameObject, row);
			ConfigurePresetRowComponents(row);
			_presetRows.Add(row);
		}
	}

	private static void ConfigurePresetRowComponents(PresetRowHost row)
	{
		if (row == null)
		{
			return;
		}
		if (row.Root != null)
		{
			ContentSizeFitter fitter = row.Root.GetComponent<ContentSizeFitter>();
			if (fitter != null)
			{
				fitter.enabled = false;
			}
			LayoutElement rootLe = row.Root.GetComponent<LayoutElement>() ?? row.Root.gameObject.AddComponent<LayoutElement>();
			rootLe.minWidth = 96f;
			rootLe.preferredWidth = 96f;
			rootLe.minHeight = 5.8f;
			rootLe.preferredHeight = 5.8f;
			rootLe.flexibleWidth = 0f;
			rootLe.flexibleHeight = 0f;
		}
		if (row.NameText != null)
		{
			row.NameText.enableWordWrapping = false;
			row.NameText.overflowMode = TextOverflowModes.Ellipsis;
			LayoutElement le = row.NameText.GetComponent<LayoutElement>() ?? row.NameText.gameObject.AddComponent<LayoutElement>();
			le.minWidth = 44.5f;
			le.preferredWidth = 44.5f;
			le.minHeight = 5.2f;
			le.preferredHeight = 5.2f;
			le.flexibleWidth = 1f;
			le.flexibleHeight = 0f;
		}
		if (row.CountText != null)
		{
			row.CountText.enableWordWrapping = false;
			LayoutElement le = row.CountText.GetComponent<LayoutElement>() ?? row.CountText.gameObject.AddComponent<LayoutElement>();
			le.minWidth = 16.0f;
			le.preferredWidth = 16.0f;
			le.minHeight = 5.2f;
			le.preferredHeight = 5.2f;
			le.flexibleWidth = 0f;
			le.flexibleHeight = 0f;
		}
	}

	private void RefreshPresetScrollLayout()
	{
		try
		{
			if (MyPresetsContainer == null)
			{
				return;
			}
			RectTransform containerRt = ((Component)MyPresetsContainer).transform as RectTransform;
			if (containerRt != null)
			{
				LayoutRebuilder.ForceRebuildLayoutImmediate(containerRt);
			}
			if (containerRt?.parent is RectTransform parentRt)
			{
				LayoutRebuilder.ForceRebuildLayoutImmediate(parentRt);
			}
			if ((UnityEngine.Object)(object)MyPresetsScrollView != null)
			{
				float prev = MyPresetsScrollView.position;
				MyPresetsScrollView.UpdateContentSize();
				MyPresetsScrollView.ScrollTo(prev, animated: false);
			}
		}
		catch
		{
		}
	}

	#endregion

	#region Official Presets & Tab Actions

	[UIAction("switch-to-custom")]
	public void OnSwitchToCustom()
	{
		SwitchToTab(2);
	}

	[UIAction("reset-custom-filter")]
	public void OnResetCustomFilter()
	{
		CustomFilter.Reset();
		Cfg.Changed();
		SyncAllUiFromConfig();
		RefreshCustomFilterSummaries();
		ScheduleCustomCandidateCount(immediate: true);
		WankoUI.SetStartStatusText("カスタム検索条件をリセットしました");
	}

	[UIAction("start-official-jpop-beginner")]
	public void OnStartOfficialJpopBeginner() => StartOfficialPreset("jpop_beginner");

	[UIAction("start-official-jpop-intermediate")]
	public void OnStartOfficialJpopIntermediate() => StartOfficialPreset("jpop_intermediate");

	[UIAction("start-official-jpop-advanced")]
	public void OnStartOfficialJpopAdvanced() => StartOfficialPreset("jpop_advanced");

	[UIAction("start-official-world-beginner")]
	public void OnStartOfficialWorldBeginner() => StartOfficialPreset("world_beginner");

	[UIAction("start-official-world-intermediate")]
	public void OnStartOfficialWorldIntermediate() => StartOfficialPreset("world_intermediate");

	[UIAction("start-official-world-advanced")]
	public void OnStartOfficialWorldAdvanced() => StartOfficialPreset("world_advanced");

	[UIAction("load-official-jpop-beginner")]
	public void OnLoadOfficialJpopBeginner() => LoadOfficialPresetToCustom("jpop_beginner");

	[UIAction("load-official-jpop-intermediate")]
	public void OnLoadOfficialJpopIntermediate() => LoadOfficialPresetToCustom("jpop_intermediate");

	[UIAction("load-official-jpop-advanced")]
	public void OnLoadOfficialJpopAdvanced() => LoadOfficialPresetToCustom("jpop_advanced");

	[UIAction("load-official-world-beginner")]
	public void OnLoadOfficialWorldBeginner() => LoadOfficialPresetToCustom("world_beginner");

	[UIAction("load-official-world-intermediate")]
	public void OnLoadOfficialWorldIntermediate() => LoadOfficialPresetToCustom("world_intermediate");

	[UIAction("load-official-world-advanced")]
	public void OnLoadOfficialWorldAdvanced() => LoadOfficialPresetToCustom("world_advanced");

	private void StartOfficialPreset(string presetId)
	{
		OfficialPresetDefinition def = OfficialPresets.FindById(presetId);
		if (def == null)
		{
			return;
		}
		FlushPendingSettings();
		Session.StartChallengeFromMenu(ChallengeMode.Preset, def.CreateFilter(), def.Name);
	}

	private void LoadOfficialPresetToCustom(string presetId)
	{
		OfficialPresetDefinition def = OfficialPresets.FindById(presetId);
		if (def == null)
		{
			return;
		}
		CustomFilter.CopyFrom(def.TemplateFilter);
		Cfg.Changed();
		SyncAllUiFromConfig();
		RefreshCustomFilterSummaries();
		ScheduleCustomCandidateCount(immediate: true);
		SwitchToTab(2);
		WankoUI.SetStartStatusText($"公式プリセット『{def.Name}』をカスタムへ読み込みました");
	}

	private void RefreshOfficialPresetButtonTexts()
	{
		SetOfficialButtonText(OfficialBtnJpopBeginner, "jpop_beginner", "JPOP 初級");
		SetOfficialButtonText(OfficialBtnJpopIntermediate, "jpop_intermediate", "JPOP 中級");
		SetOfficialButtonText(OfficialBtnJpopAdvanced, "jpop_advanced", "JPOP 上級");
		SetOfficialButtonText(OfficialBtnWorldBeginner, "world_beginner", "全世界 初級");
		SetOfficialButtonText(OfficialBtnWorldIntermediate, "world_intermediate", "全世界 中級");
		SetOfficialButtonText(OfficialBtnWorldAdvanced, "world_advanced", "全世界 上級");
	}

	private void SetOfficialButtonText(Button button, string id, string displayName)
	{
		if (button == null)
		{
			return;
		}
		string countText;
		if (!SongDetailsBridge.DataReady)
		{
			countText = "読込中…";
		}
		else if (_officialCounts.TryGetValue(id, out int count) && count >= 0)
		{
			countText = $"{count:N0}曲";
		}
		else
		{
			countText = "集計中…";
		}
		TMP_Text tmp = button.GetComponentInChildren<TMP_Text>(includeInactive: true);
		if (tmp != null)
		{
			tmp.text = $"▶ {displayName} ({countText})";
		}
	}

	#endregion

	#region Debounced Background Candidate Counting

	private void ScheduleCustomCandidateCount(bool immediate)
	{
		if (!SongDetailsBridge.DataReady)
		{
			_customCount = -1;
			RefreshCustomCountLabel();
			return;
		}
		if (Plugin.Runner == null)
		{
			return;
		}
		if (_customCountDebounceCoroutine != null)
		{
			try
			{
				Plugin.Runner.Stop(_customCountDebounceCoroutine);
			}
			catch
			{
			}
			_customCountDebounceCoroutine = null;
		}
		if (immediate)
		{
			TriggerCustomCandidateCountTask();
		}
		else
		{
			_customCountDebounceCoroutine = Plugin.Runner.Run(DebouncedCustomCountRoutine());
		}
	}

	private IEnumerator DebouncedCustomCountRoutine()
	{
		yield return new WaitForSecondsRealtime(0.25f);
		_customCountDebounceCoroutine = null;
		TriggerCustomCandidateCountTask();
	}

	private void TriggerCustomCandidateCountTask()
	{
		if (!SongDetailsBridge.DataReady)
		{
			_customCount = -1;
			RefreshCustomCountLabel();
			return;
		}
		int gen = ++_customCountGeneration;
		FilterCriteria snapshot = CustomFilter.Clone();
		HashSet<string> ownedHashes = (snapshot.OwnershipFilter != OwnershipFilter.All)
			? SongCoreBridge.GetOwnedLevelHashesUpper()
			: null;

		if (CustomCountText != null)
		{
			CustomCountText.text = "該当: 集計中…";
		}

		Task.Run(delegate
		{
			int count = SongDetailsBridge.CountCandidates(snapshot, ownedHashes);
			MainThread.Post(delegate
			{
				if (gen != _customCountGeneration)
				{
					return;
				}
				_customCount = count;
				RefreshCustomCountLabel();
			});
		});
	}

	private void RefreshCustomCountLabel()
	{
		if (CustomCountText == null)
		{
			return;
		}
		if (!SongDetailsBridge.DataReady)
		{
			CustomCountText.text = "該当: 読込中…";
		}
		else if (_customCount == -2)
		{
			CustomCountText.text = "<color=#FFB74D>該当: BLカタログ未取得</color>";
		}
		else if (_customCount < 0)
		{
			CustomCountText.text = "該当: 集計中…";
		}
		else if (_customCount == 0)
		{
			CustomCountText.text = "<color=#FF8080>該当: 0曲</color>";
		}
		else
		{
			CustomCountText.text = $"該当: {_customCount:N0}曲";
		}
	}

	private void TriggerAllPresetCountsAsync()
	{
		if (!SongDetailsBridge.DataReady)
		{
			RefreshOfficialPresetButtonTexts();
			RebuildMyPresetsList();
			return;
		}
		int gen = ++_presetCountGeneration;
		List<(string Id, FilterCriteria Filter)> officialJobs = new List<(string, FilterCriteria)>(OfficialPresets.All.Count);
		for (int i = 0; i < OfficialPresets.All.Count; i++)
		{
			OfficialPresetDefinition def = OfficialPresets.All[i];
			officialJobs.Add((def.Id, def.CreateFilter()));
		}

		List<SavedPreset> savedSnapshot = (Cfg.SavedPresets ?? new List<SavedPreset>())
			.Where((SavedPreset p) => p != null)
			.Select((SavedPreset p) => p.Clone())
			.ToList();

		bool needsOwned = savedSnapshot.Any((SavedPreset p) => p.Filter != null && p.Filter.OwnershipFilter != OwnershipFilter.All);
		HashSet<string> ownedHashes = needsOwned ? SongCoreBridge.GetOwnedLevelHashesUpper() : null;

		Task.Run(delegate
		{
			Dictionary<string, int> officialResults = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			for (int i = 0; i < officialJobs.Count; i++)
			{
				officialResults[officialJobs[i].Id] = SongDetailsBridge.CountCandidates(officialJobs[i].Filter, ownedHashes);
			}
			Dictionary<string, int> savedResults = new Dictionary<string, int>(StringComparer.Ordinal);
			for (int i = 0; i < savedSnapshot.Count; i++)
			{
				SavedPreset sp = savedSnapshot[i];
				savedResults[sp.Id] = SongDetailsBridge.CountCandidates(sp.Filter, ownedHashes);
			}
			MainThread.Post(delegate
			{
				if (gen != _presetCountGeneration)
				{
					return;
				}
				_officialCounts.Clear();
				foreach (KeyValuePair<string, int> kv in officialResults)
				{
					_officialCounts[kv.Key] = kv.Value;
				}
				_savedCounts.Clear();
				foreach (KeyValuePair<string, int> kv in savedResults)
				{
					_savedCounts[kv.Key] = kv.Value;
				}
				RefreshOfficialPresetButtonTexts();
				RebuildMyPresetsList();
			});
		});
	}

	#endregion

	#region Mode Start & Web Ranking Actions

	[UIAction("start-challenge")]
	public void OnStartChallenge()
	{
		FlushPendingSettings();
		Session.StartChallengeFromMenu(ChallengeMode.Normal);
	}

	[UIAction("start-normal")]
	public void OnStartNormal()
	{
		FlushPendingSettings();
		Session.StartChallengeFromMenu(ChallengeMode.Normal);
	}

	[UIAction("start-unconditional")]
	public void OnStartUnconditional()
	{
		FlushPendingSettings();
		Session.StartChallengeFromMenu(ChallengeMode.Unconditional);
	}

	[UIAction("start-stepup-bl")]
	public void OnStartStepUpBL()
	{
		FlushPendingSettings();
		Session.StartChallengeFromMenu(ChallengeMode.StepUpBL);
	}

	[UIAction("start-stepup")]
	public void OnStartStepUp()
	{
		FlushPendingSettings();
		Session.StartChallengeFromMenu(ChallengeMode.StepUp);
	}

	[UIAction("start-endurance")]
	public void OnStartEndurance()
	{
		FlushPendingSettings();
		Session.StartChallengeFromMenu(ChallengeMode.Endurance);
	}

	[UIAction("open-ranking-web")]
	public void OnOpenRankingWeb()
	{
		FlushPendingSettings();
		string url = (Cfg.LeaderboardWebUrl ?? string.Empty).Trim();
		if (string.IsNullOrEmpty(url) || (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
		{
			url = DefaultLeaderboardWebUrl;
		}
		try
		{
			Application.OpenURL(url);
			Plugin.Log?.Info("[BeatWanko] Opened ranking web URL: " + url);
			WankoUI.SetStartStatusText("PCのブラウザでWebランキングを開きました");
		}
		catch (Exception ex)
		{
			Plugin.Log?.Warn("[BeatWanko] Failed to open ranking web URL: " + ex.Message);
			WankoUI.SetStartStatusText("ブラウザを開けませんでした");
		}
	}

	#endregion
}
