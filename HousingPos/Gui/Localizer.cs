namespace HousingPos.Gui
{
    /// <summary>
    /// HousingPos Renewed currently uses English as its sole supported UI language.
    /// Keeping this small adapter preserves existing call sites while removing
    /// the legacy Chinese translation table.
    /// </summary>
    internal sealed class Localizer
    {
        public string Language { get; set; } = "en";

        public Localizer(string language = "en")
        {
            Language = "en";
        }

        public string Localize(string message)
        {
            return message;
        }
    }
}