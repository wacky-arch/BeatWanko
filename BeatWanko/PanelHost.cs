using BeatSaberMarkupLanguage.Attributes;
using TMPro;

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

	[UIAction("close-lid")]
	public void OnCloseLid()
	{
		Session.RequestCloseLid();
	}
}
