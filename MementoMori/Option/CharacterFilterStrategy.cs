namespace MementoMori;

public enum CharacterFilterStrategy
{
    /// <summary>
    /// Does not include this character
    /// </summary>
    Character,

    /// <summary>
    /// This character's stats are higher than the player's own character
    /// </summary>
    PropertyMoreThanSelf
}