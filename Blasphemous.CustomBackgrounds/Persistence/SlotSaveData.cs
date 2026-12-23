using System.Collections.Generic;

namespace Blasphemous.CustomBackgrounds.Persistence;

/// <summary>
/// Contains save data that are specific to in-game save slots.
/// </summary>
public class SlotSaveData : Blasphemous.ModdingAPI.Persistence.SlotSaveData
{
    public List<ModMapMarkSaveData> modMapMarks = new();
}
