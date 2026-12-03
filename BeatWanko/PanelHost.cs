using BeatSaberMarkupLanguage.Attributes;
using TMPro;
using UnityEngine.UI;

namespace BeatWanko;

internal sealed class PanelHost
{
	[UIComponent("mode-title")]
	public TextMeshProUGUI ModeTitleText;

	[UIComponent("cups-text")]
	public TextMeshProUGUI CupsText;

	[UIComponent("song-text")]
	public TextMeshProUGUI SongText;

	[UIComponent("mapper-text")]
	public TextMeshProUGUI MapperText;

	[UIComponent("status-text")]
	public TextMeshProUGUI StatusText;

	[UIComponent("count-text")]
	public TextMeshProUGUI CountText;

	[UIComponent("lid-hint-text")]
	public TextMeshProUGUI LidHintText;

	[UIComponent("bowl-slot-0")]
	public Button BowlSlot0;

	[UIComponent("bowl-slot-1")]
	public Button BowlSlot1;

	[UIComponent("bowl-slot-2")]
	public Button BowlSlot2;

	[UIComponent("lid-slot-0")]
	public Button LidSlot0;

	[UIComponent("lid-slot-1")]
	public Button LidSlot1;

	[UIComponent("lid-slot-2")]
	public Button LidSlot2;

	[UIAction("noop-lid")]
	public void OnNoopLid()
	{
	}
}
