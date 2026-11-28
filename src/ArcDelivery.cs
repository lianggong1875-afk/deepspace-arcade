using System;
using System.Collections.Generic;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 银狼 7699 电话订货交付（按货单逐件发放，已交件号记在存档里防重发）与刻录机芯片配方校验。
    /// </summary>
    internal static class ArcDelivery
    {
        internal static void OnWorldLoaded() { }

        internal static bool PackAvailable(ArcSilverWolf.PackType pack, int day, out string reason)
        {
            reason = null;
            switch (pack)
            {
                case ArcSilverWolf.PackType.BurnPack:
                    if (ArcSupply.EligibleMirrorChipIds(day).Count > 0) return true;
                    reason = "no-eligible-mirror";
                    return false;
                case ArcSilverWolf.PackType.HardwarePack:
                case ArcSilverWolf.PackType.RefurbPack:
                case ArcSilverWolf.PackType.MachinePack:
                    return true;
                default:
                    reason = "none";
                    return false;
            }
        }

        internal static List<string> BuildPackManifest(ArcSilverWolf.PackType pack, int day, out string reason)
        {
            reason = null;
            List<string> list = new List<string>();
            switch (pack)
            {
                case ArcSilverWolf.PackType.BurnPack:
                    for (int i = 0; i < 4; i++) list.Add(ArcDiscs.IdBlank);
                    for (int i = 0; i < 2; i++)
                    {
                        string chip = ArcSupply.PickRandomMirrorChipId(day);
                        if (chip == null) { reason = "no-eligible-mirror"; return null; }
                        list.Add(chip);
                    }
                    return list;

                case ArcSilverWolf.PackType.HardwarePack:
                    list.Add("hw_console");
                    list.Add(ArcSilverWolf.RandomGpuId());
                    list.Add(ArcSilverWolf.RandomRamId());
                    list.Add(ArcSilverWolf.RandomRamId());
                    return list;

                case ArcSilverWolf.PackType.RefurbPack:
                    list.Add(ArcRefurbish.IdRefurbKit);
                    list.Add(ArcRefurbish.IdRefurbKit);
                    list.Add(ArcRefurbish.IdDiscPolish);
                    list.Add(ArcRefurbish.IdDiscPolish);
                    list.Add(ArcStorage.IdCase);
                    return list;

                case ArcSilverWolf.PackType.MachinePack:
                    list.Add(ArcMachines.IdBurner);
                    list.Add(ArcMachines.IdBlankChip);
                    return list;

                default:
                    reason = "none";
                    return null;
            }
        }

        internal static bool WriteManifest(List<string> manifest)
        {
            if (manifest == null || manifest.Count == 0) return false;
            return ArcState.SetText(ArcState.VarPendingPackItems, string.Join(",", manifest.ToArray()))
                && ArcState.SetValue(ArcState.VarPendingPackDone, 0);
        }

        private static List<string> ReadManifest()
        {
            string raw = ArcState.GetText(ArcState.VarPendingPackItems, "");
            if (string.IsNullOrEmpty(raw)) return null;
            List<string> list = new List<string>();
            foreach (string p in raw.Split(','))
                if (!string.IsNullOrEmpty(p)) list.Add(p);
            return list.Count == 0 ? null : list;
        }

        internal static void DeliverPendingPack()
        {
            try
            {
                if (!ArcState.Has(ArcState.FlagPackPending)) return;
                int day = ArcSupply.Today();
                ArcSilverWolf.PackType pack = (ArcSilverWolf.PackType)ArcState.GetValue(ArcState.VarPendingPack, 0);
                List<string> manifest = ReadManifest();

                if (manifest == null)
                {
                    string reason;
                    manifest = BuildPackManifest(pack, day, out reason);
                    if (manifest == null || !WriteManifest(manifest))
                    {
                        ArcLog.Error("silver wolf delivery manifest unrecoverable (" + (reason ?? "write failed") + "), clearing pending lock");
                        ClearPendingPackState();
                        return;
                    }
                }

                PlayerStore store = ArcHost.Store;
                if (store == null)
                {
                    ArcLog.Warn("silver wolf delivery skipped: PlayerStore unavailable");
                    return;
                }

                try
                {
                    int done = Math.Max(0, Math.Min(ArcState.GetValue(ArcState.VarPendingPackDone, 0), manifest.Count));
                    int placedCount = 0;
                    int skippedCount = 0;
                    for (int i = done; i < manifest.Count; i++)
                    {
                        string id = manifest[i];
                        if (id.StartsWith(ArcMachines.PrefixBurnChip, StringComparison.Ordinal)
                            && !ArcSupply.IsEligibleMirrorChip(id, day))
                        {
                            ArcLog.Warn("silver wolf delivery skipped: mirror not eligible " + id);
                            skippedCount++;
                            continue;
                        }

                        // P1-4：货到付款改走 identifier 重载，原版先判 frontInvinvElement.CanTakeAnything()，
                        // 柜台全满时直接返回 false 且不创建/销毁物品实例（避免传 GameItem 重载触发 TryAcceptAllOrDestroy 静默销毁）。
                        bool placed = false;
                        try { placed = store.TryAddDirectSellingItemToTable(id, isOwend: false); }
                        catch (Exception itemEx) { ArcLog.Error("silver wolf delivery item failed: " + id, itemEx); }

                        if (!placed)
                        {
                            ArcLog.Warn("silver wolf delivery item skipped (counter full or missing): " + id);
                            skippedCount++;
                            continue;
                        }

                        placedCount++;
                        ArcState.SetValue(ArcState.VarPendingPackDone, i + 1);
                    }

                    ArcLog.Info("silver wolf delivery completed: placed=" + placedCount + "/" + manifest.Count
                                + (skippedCount > 0 ? (" skipped=" + skippedCount) : ""));
                }
                finally
                {
                    // 银狼已经到店交货：无论柜台杂物挡掉部分单件还是单件抛出异常，
                    // 都必须在 finally 中无条件释放待单状态，绝不把 7699 永久锁死在「配送中」。
                    ClearPendingPackState();
                }
            }
            catch (Exception e) { ArcLog.Error("silver wolf delivery failed", e); }
        }

        internal static void ClearPendingPackState()
        {
            ArcState.Clear(ArcState.FlagPackPending);
            ArcState.SetValue(ArcState.VarPendingPack, 0);
            ArcState.SetValue(ArcState.VarPendingPackOrder, 0);
            ArcState.SetValue(ArcState.VarPendingPackDone, 0);
            ArcState.SetValue(ArcState.VarPendingPackDueDay, 0);
            ArcState.SetText(ArcState.VarPendingPackItems, "");
            ArcState.SetText(ArcState.VarPendingPackLock, "");
            ArcState.SetText(ArcState.VarPendingPackHeal, "");
        }
    }

    /// <summary>刻录机芯片配方与发行档期校验。</summary>
    internal static class ArcBurnRecipe
    {
        internal static bool IsExactBurnChipId(string id)
        {
            if (string.IsNullOrEmpty(id) || !id.StartsWith(ArcMachines.PrefixBurnChip, StringComparison.Ordinal))
                return false;
            return ArcDiscs.Find(id.Substring(ArcMachines.PrefixBurnChip.Length)) != null;
        }

        internal static ArcDiscs.Title TitleOf(GameItem chip)
        {
            if (chip == null || !IsExactBurnChipId(chip.identifier)) return null;
            return ArcDiscs.Find(chip.identifier.Substring(ArcMachines.PrefixBurnChip.Length));
        }

        private static string Verify(GameItem machine, GameItem chip, int day)
        {
            if (!ArcMachines.IsBurner(machine)) return "not-burner";
            if (chip == null) return "no-chip";
            if (!IsExactBurnChipId(chip.identifier) || !chip.IsTag(ArcMachines.TagBurnChip))
                return "not-burn-chip";
            return ArcSupply.BurnDenyReason(chip.identifier, day);
        }

        internal static string GateReady(GameItem machine, GameItem chip, int day) => Verify(machine, chip, day);
        internal static string GateWorking(GameItem machine, GameItem chip, int day) => Verify(machine, chip, day);
        internal static string GateOutput(GameItem machine, GameItem chip, int day) => Verify(machine, chip, day);
    }
}
