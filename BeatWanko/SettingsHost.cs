using System;
using System.Collections.Generic;
using System.Linq;
using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.Parser;
using HMUI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BeatWanko;

internal sealed class SettingsHost
{
	public static readonly SettingsHost Instance = new SettingsHost();

	internal BSMLParserParams ParserParams;

	internal void FlushPendingSettings()
	{
		try
		{
			ParserParams?.EmitEvent("apply");
		}
		catch
		{
		}
	}

	[UIComponent("header-title")]
	public TextMeshProUGUI HeaderTitleText;

	[UIObject("start-status-row")]
	public GameObject StartStatusRow;

	[UIComponent("start-status")]
	public TextMeshProUGUI StartStatusText;

	[UIComponent("post-download-wait-info")]
	public TextMeshProUGUI PostDownloadWaitInfoText;

	[UIAction("#post-parse")]
	public void OnPostParse()
	{
		try
		{
			if (HeaderTitleText != null)
			{
				HeaderTitleText.text = "BeatWanko（わんこそばチャレンジ）v" + LeaderboardClient.ModVersion;
			}
			bool hasStatus = StartStatusText != null && !string.IsNullOrEmpty(StartStatusText.text);
			if (StartStatusRow != null)
			{
				StartStatusRow.SetActive(hasStatus);
			}
			RefreshPostDownloadWaitInfo(forceRefresh: true);
			RefreshScrollLayout();
		}
		catch
		{
		}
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

	internal void RefreshScrollLayout()
	{
		try
		{
			RectTransform rectTransform = ((StartStatusRow != null) ? StartStatusRow.transform.parent : StartStatusText?.transform?.parent?.parent) as RectTransform;
			if ((UnityEngine.Object)(object)rectTransform == null)
			{
				return;
			}
			LayoutRebuilder.ForceRebuildLayoutImmediate(rectTransform);
			if (rectTransform.parent is RectTransform parentRect)
			{
				LayoutRebuilder.ForceRebuildLayoutImmediate(parentRect);
			}
			ScrollView scrollView = rectTransform.GetComponentInParent<ScrollView>();
			if ((UnityEngine.Object)(object)scrollView != null)
			{
				float prevPos = scrollView.position;
				scrollView.UpdateContentSize();
				if (prevPos > 0.01f)
				{
					scrollView.ScrollTo(prevPos, animated: false);
				}
			}
		}
		catch
		{
		}
	}

	private static readonly string[] DifficultyNames = new string[5] { "Easy", "Normal", "Hard", "Expert", "ExpertPlus" };

	private static PluginConfig Cfg => PluginConfig.Instance ?? new PluginConfig();

	[UIValue("difficulty-options")]
	public List<object> DifficultyOptions => DifficultyNames.Cast<object>().ToList();

	[UIValue("enable-ranking-submission")]
	public bool EnableRankingSubmission
	{
		get
		{
			return Cfg.EnableRankingSubmission;
		}
		set
		{
			Cfg.EnableRankingSubmission = value;
		}
	}

	[UIValue("continue-on-fail")]
	public bool ContinueOnFail
	{
		get
		{
			return Cfg.ContinueOnFail;
		}
		set
		{
			Cfg.ContinueOnFail = value;
		}
	}

	[UIValue("interval-seconds")]
	public float IntervalSeconds
	{
		get
		{
			return Cfg.IntervalSeconds;
		}
		set
		{
			Cfg.IntervalSeconds = value;
		}
	}

	[UIValue("download-timeout")]
	public float DownloadTimeoutSeconds
	{
		get
		{
			return Cfg.DownloadTimeoutSeconds;
		}
		set
		{
			Cfg.DownloadTimeoutSeconds = value;
		}
	}

	[UIValue("auto-post-download-wait")]
	public bool AutoPostDownloadWait
	{
		get
		{
			return Cfg.AutoPostDownloadWait;
		}
		set
		{
			Cfg.AutoPostDownloadWait = value;
			RefreshPostDownloadWaitInfo(forceRefresh: false);
		}
	}

	[UIValue("post-download-wait")]
	public float PostDownloadWaitSeconds
	{
		get
		{
			return Cfg.PostDownloadWaitSeconds;
		}
		set
		{
			Cfg.PostDownloadWaitSeconds = value;
			RefreshPostDownloadWaitInfo(forceRefresh: false);
		}
	}

	[UIValue("min-difficulty")]
	public object MinDifficulty
	{
		get
		{
			return DifficultyNames[Mathf.Clamp(Cfg.MinDifficulty, 0, 4)];
		}
		set
		{
			int idx = Array.IndexOf(DifficultyNames, value as string);
			if (idx >= 0)
			{
				Cfg.MinDifficulty = idx;
			}
		}
	}

	[UIValue("max-difficulty")]
	public object MaxDifficulty
	{
		get
		{
			return DifficultyNames[Mathf.Clamp(Cfg.MaxDifficulty, 0, 4)];
		}
		set
		{
			int idx = Array.IndexOf(DifficultyNames, value as string);
			if (idx >= 0)
			{
				Cfg.MaxDifficulty = idx;
			}
		}
	}

	[UIValue("min-stars")]
	public float MinStars
	{
		get
		{
			return Cfg.MinStars;
		}
		set
		{
			Cfg.MinStars = value;
		}
	}

	[UIValue("max-stars")]
	public float MaxStars
	{
		get
		{
			return Cfg.MaxStars;
		}
		set
		{
			Cfg.MaxStars = value;
		}
	}

	[UIValue("min-nps")]
	public float MinNps
	{
		get
		{
			return Cfg.MinNps;
		}
		set
		{
			Cfg.MinNps = value;
		}
	}

	[UIValue("max-nps")]
	public float MaxNps
	{
		get
		{
			return Cfg.MaxNps;
		}
		set
		{
			Cfg.MaxNps = value;
		}
	}

	[UIValue("min-length")]
	public float MinLengthSeconds
	{
		get
		{
			return Cfg.MinLengthSeconds;
		}
		set
		{
			Cfg.MinLengthSeconds = Mathf.RoundToInt(value);
		}
	}

	[UIValue("max-length")]
	public float MaxLengthSeconds
	{
		get
		{
			return Cfg.MaxLengthSeconds;
		}
		set
		{
			Cfg.MaxLengthSeconds = Mathf.RoundToInt(value);
		}
	}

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

	public const string DefaultLeaderboardWebUrl = "https://beatwanko.pages.dev/";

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
}
