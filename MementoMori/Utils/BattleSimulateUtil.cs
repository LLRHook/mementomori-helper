using MementoMori.Ortega.Share.Data.Battle;
using MementoMori.Ortega.Share.Enums.Battle.Skill;

namespace MementoMori.Utils;

public static class BattleSimulateUtil
{
    public static string GetName(this EffectGroup effectGroup)
    {
        var effectGroupMb = EffectGroupTable.GetById(effectGroup.EffectGroupId);
        return TextResourceTable.Get(effectGroupMb.NameKey);
    }

    public static List<string> GetEffectNames(this EffectGroup effectGroup)
    {
        return effectGroup.Effects.Select(d => d.GetEffectDesc()).ToList();
    }

    private static string GetEffectDesc(this Effect effect)
    {
        var desc = effect.EffectType.GetDesc();
        if (effect.EffectType < EffectType.SpeedUp) return "None";
        if (effect.EffectType < EffectType.HitRateUp) return $"{desc} {effect.EffectValue}";

        if (effect.EffectType < EffectType.DamageGuard) return $"{desc} {effect.EffectValue}%";

        if (effect.EffectType < EffectType.ActiveSkill1Enhance) return desc;

        if (effect.EffectType < EffectType.SpeedDown) return desc;

        if (effect.EffectType < EffectType.HitRateDown) return $"{desc} {effect.EffectValue}";
        if (effect.EffectType < EffectType.Stun) return $"{desc} {effect.EffectValue}%";
        if (effect.EffectType < EffectType.HpRecoveryForbidden) return desc;

        return desc;

        //
        //
        // return effect.EffectType switch
        // {
        //     EffectType.AttackPowerUp => $"Attack up: {effect.EffectValue}",
        //     EffectType.DefenseDown => $"Defense down: {effect.EffectValue}",
        //     EffectType.CriticalResistRateDown => $"Crit resist rate down: {effect.EffectValue}%",
        //     EffectType.ReceiveDamageUp => $"Damage taken up: {effect.EffectValue}%",
        //     EffectType.GiveDamageDown => $"Damage dealt down: {effect.EffectValue}%",
        //     EffectType.AvoidanceForbidden => "Cannot evade",
        //     EffectType.Shield1 => $"Shield: {effect.EffectValue}",
        //     EffectType.SpeedUp => $"Speed up: {effect.EffectValue}",
        //     EffectType.CriticalRateUp=> $"Crit rate up: {effect.EffectValue}%",
        //     EffectType.DefensePenetrationUp=> $"Defense penetration up: {effect.EffectValue}",
        //     EffectType.GiveDamageUp=> $"Damage dealt up: {effect.EffectValue}%",
        //     EffectType.DefenseUp=> $"Defense up: {effect.EffectValue}%",
        //     EffectType.DebuffGuard=> $"Immune to debuffs",
        //     EffectType.AvoidanceRateUp=> $"Evasion rate up: {effect.EffectValue}%",
        //     EffectType.CriticalResistRateUp=> $"Crit resist rate up: {effect.EffectValue}%",
        //     _ => $"{effect.EffectType}: {effect.EffectValue}"
        // };
    }


    public static UnitData GetUnitData(this BattleFieldCharacter battleFieldCharacter)
    {
        switch (battleFieldCharacter.UnitType)
        {
            case UnitType.Character:
            {
                var characterMb = CharacterTable.GetById(battleFieldCharacter.UnitId);
                var characterName = TextResourceTable.Get(characterMb.NameKey);
                return new UnitData {Name = characterName, Level = battleFieldCharacter.CharacterLevel, IsAttacker = battleFieldCharacter.DefaultPosition.IsAttacker};
                break;
            }
            // case UnitType.AutoBattleEnemy:
            //     break;
            // case UnitType.DungeonBattleEnemy:
            //     break;
            // case UnitType.GuildRaidBoss:
            //     break;
            case UnitType.BossBattleEnemy:
            {
                var bossBattleEnemyMb = BossBattleEnemyTable.GetById(battleFieldCharacter.UnitId);
                var bossBattleEnemyName = TextResourceTable.Get(bossBattleEnemyMb.NameKey);
                return new UnitData {Name = bossBattleEnemyName, Level = bossBattleEnemyMb.EnemyRank, IsAttacker = battleFieldCharacter.DefaultPosition.IsAttacker};
                break;
            }
            // case UnitType.TowerBattleEnemy:
            //     break;
            // case UnitType.LocalRaidEnemy:
            //     break;
            default:
                throw new ArgumentOutOfRangeException("battleFieldCharacter.UnitType");
        }
    }

    public class UnitData
    {
        public string Name { get; set; }
        public long Level { get; set; }
        public bool IsAttacker { get; set; }
    }
}