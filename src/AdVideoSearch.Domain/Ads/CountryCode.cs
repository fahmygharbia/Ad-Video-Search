namespace AdVideoSearch.Domain.Ads;

/// <summary>
/// The countries the product can search. A source that cannot serve a country is dropped
/// before the fan-out with the reason on its chip (design 6, step 3). The wire codes live in
/// each adapter's endpoints class, not here.
/// </summary>
public enum CountryCode
{
    Egypt = 1,
    SaudiArabia = 2,
    UnitedArabEmirates = 3,
    UnitedStates = 4,
}
