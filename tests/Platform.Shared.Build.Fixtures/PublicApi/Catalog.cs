namespace PublicApi;

/// <summary>A package's public type, described.</summary>
public static class Catalog
{
    /// <summary>A described member: it builds.</summary>
    public static int Described => 1;

    public static int Undescribed => 2;

    /// <summary>A described member with a parameter left out of its description.</summary>
    /// <param name="price">The price, in cents.</param>
    public static int Discounted(int price, int percent) => price * (100 - percent) / 100;
}
