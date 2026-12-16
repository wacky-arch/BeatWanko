using System;

namespace BeatWanko;

public class SavedPreset
{
	public virtual string Id { get; set; } = Guid.NewGuid().ToString("N");

	public virtual string Name { get; set; } = string.Empty;

	public virtual FilterCriteria Filter { get; set; } = new FilterCriteria();

	/// <summary>
	/// Creates an independent deep copy of this saved preset.
	/// </summary>
	public SavedPreset Clone()
	{
		return new SavedPreset
		{
			Id = string.IsNullOrEmpty(Id) ? Guid.NewGuid().ToString("N") : Id,
			Name = Name ?? string.Empty,
			Filter = (Filter != null ? Filter.Clone() : new FilterCriteria())
		};
	}
}
