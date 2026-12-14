namespace AdVideoSearch.Domain.Billing;

/// <summary>
/// A plan's name and description in one language. The product ships in Arabic, English and Spanish,
/// so the text a buyer reads is a property of the plan per language rather than a single string the
/// screen would have to translate itself.
/// </summary>
public sealed record PlanTranslation(string Language, string Name, string Description);
