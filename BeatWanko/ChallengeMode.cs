namespace BeatWanko;

public enum ChallengeMode
{
	Normal = 0,
	Unconditional = 1,
	StepUp = 2,
	Endurance = 3,
	Preset = 4,
	StepUpBL = 5
}

internal static class ChallengeModeExtensions
{
	public const int StepUpMaxStep = 14;

	public const int StepUpBLMaxStep = 13;

	public const float EnduranceMaxNps = 8f;

	public static bool IsRanked(this ChallengeMode mode)
	{
		return mode == ChallengeMode.Unconditional || mode == ChallengeMode.StepUpBL || mode == ChallengeMode.Endurance;
	}

	public static int GetStepUpMaxStep(this ChallengeMode mode)
	{
		return mode switch
		{
			ChallengeMode.StepUpBL => StepUpBLMaxStep,
			ChallengeMode.StepUp => StepUpMaxStep,
			_ => 0
		};
	}

	public static string FormatStepBandLabel(this ChallengeMode mode, int stepBand)
	{
		if (stepBand <= 0)
		{
			return string.Empty;
		}
		if (mode == ChallengeMode.StepUpBL)
		{
			if (stepBand == 1)
			{
				return "★〜2台";
			}
			if (stepBand >= StepUpBLMaxStep)
			{
				return "★14+";
			}
			return $"★{stepBand + 1}台";
		}
		return (stepBand == 1) ? "★0〜1台" : $"★{stepBand}台";
	}

	public static bool IsPauseDisabled(this ChallengeMode mode)
	{
		return mode == ChallengeMode.Endurance;
	}

	public static string ToApiMode(this ChallengeMode mode)
	{
		return mode switch
		{
			ChallengeMode.Unconditional => "unconditional",
			ChallengeMode.StepUp => "stepup",
			ChallengeMode.StepUpBL => "stepup_bl",
			ChallengeMode.Endurance => "endurance",
			ChallengeMode.Preset => "preset",
			_ => "normal"
		};
	}

	public static string DisplayName(this ChallengeMode mode)
	{
		return mode.DisplayName(null);
	}

	public static string DisplayName(this ChallengeMode mode, string presetName)
	{
		return mode switch
		{
			ChallengeMode.Unconditional => "無条件☠ランキング",
			ChallengeMode.StepUp => "SS★ステップアップ",
			ChallengeMode.StepUpBL => "★ BLステップアップ",
			ChallengeMode.Endurance => "耐久💪ランキング",
			ChallengeMode.Preset => string.IsNullOrWhiteSpace(presetName) ? "プリセット" : presetName,
			_ => "カスタム"
		};
	}

	public static string ShortBadge(this ChallengeMode mode)
	{
		return mode.ShortBadge(null);
	}

	public static string ShortBadge(this ChallengeMode mode, string presetName)
	{
		return mode switch
		{
			ChallengeMode.Unconditional => "無条件☠",
			ChallengeMode.StepUp => "SS★ステップアップ",
			ChallengeMode.StepUpBL => "★ BLステップアップ",
			ChallengeMode.Endurance => "耐久💪",
			ChallengeMode.Preset => string.IsNullOrWhiteSpace(presetName) ? "プリセット" : presetName,
			_ => "カスタム"
		};
	}
}
