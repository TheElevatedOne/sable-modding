using System;
using Core.GameManagerStates;

namespace Picnic
{
    // Save slots and saving.
    public static class Saves
    {
        public static SaveManager Manager => Singletons.Get<SaveManager>();

        // Summary of one slot, as the title screen shows it.
        public readonly struct SlotInfo
        {
            public readonly int Slot;
            public readonly bool Used;
            public readonly string Id;
            public readonly int MasksCollected;
            public readonly TimeSpan PlayTime;
            public readonly DateTime LastSaved;

            internal SlotInfo(int slot, bool used, SaveData d)
            {
                Slot = slot;
                Used = used;
                Id = used ? d.ID : null;
                MasksCollected = used ? d.masksCollected : 0;
                PlayTime = used ? TimeSpan.FromSeconds(d.playSessionTimeInSeconds) : TimeSpan.Zero;
                LastSaved = used && d.dateTimeTicks > 0 ? new DateTime(d.dateTimeTicks) : default;
            }

            public override string ToString() => Used ? $"slot {Slot}: masks={MasksCollected} time={PlayTime} saved={LastSaved}" : $"slot {Slot}: empty";
        }

        public static int SlotCount => Manager?.SaveFileCount ?? 0;

        public static bool IsSlotUsed(int slot) => Manager?.IsSaveFileSlotNotEmpty(slot) ?? false;

        public static SlotInfo GetSlot(int slot)
        {
            var m = Manager;
            if (m == null) return new SlotInfo(slot, false, default);
            bool used = m.IsSaveFileSlotNotEmpty(slot);
            return new SlotInfo(slot, used, used ? m.GetSaveData(slot) : default);
        }

        public static SlotInfo[] GetSlots()
        {
            var result = new SlotInfo[SlotCount];
            for (int i = 0; i < result.Length; i++) result[i] = GetSlot(i);
            return result;
        }

        // Slot of the save that is loaded, or -1.
        public static int CurrentSlot => Manager?.LastLoadedSaveSlot ?? -1;
        public static bool CanSave => Manager?.CanSave ?? false;
        public static bool Saving => SaveManager.SaveInProgress || SaveManager.AutoSaveInProgress;

        // Saves to the current slot, like the pause menu does. Returns false if saving isn't possible now.
        public static bool Save()
        {
            var m = Manager;
            if (m == null || !m.CanSave) return false;
            m.Save();
            return true;
        }

        // UNTESTED. From the title screen: loads a used slot, the way the title screen's load menu does (LoadExistingFile
        // message). Returns false when not on the title screen.
        public static bool Load(int slot)
        {
            if (Game.CurrentState?.TryCast<TitleScreenState>() == null || !IsSlotUsed(slot)) return false;
            Events.Publish(new Messages.SaveFiles.LoadExistingFile(slot));
            return true;
        }

        // Most recently saved used slot, or -1.
        public static int MostRecentSlot
        {
            get
            {
                int best = -1;
                DateTime bestTime = DateTime.MinValue;
                foreach (var s in GetSlots())
                    if (s.Used && s.LastSaved >= bestTime) { best = s.Slot; bestTime = s.LastSaved; }
                return best;
            }
        }

        // Deletes a save slot from disk. Irreversible.
        public static bool Delete(int slot)
        {
            var m = Manager;
            if (m == null || !m.CanDeleteSaveFile(slot)) return false;
            m.TryDeleteSaveFile(slot);
            return true;
        }
    }
}
