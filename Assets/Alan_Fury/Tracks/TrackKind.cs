/// <summary>
/// Источник метки запаха/маршрута и тип взаимодействия с окружением.
/// Не путать с cue восприятия (NpcPerception.ReportCue) — это отдельная система.
/// </summary>
public static class TrackKind
{
    public enum Source
    {
        Player,
        Wolf,
        Deer,
        Unknown
    }

    public enum Interaction
    {
        /// <summary>Примятая трава / след ноги.</summary>
        Flatten,
        /// <summary>Оброненная шерсть, клок.</summary>
        Drop,
        /// <summary>Сломанная ветка / куст.</summary>
        Break
    }
}
