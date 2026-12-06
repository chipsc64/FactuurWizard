using FactuurWizard.Core.Model;
using FactuurWizard.Pdf;

namespace FactuurWizard.Tests;

public class FactuurPdfTests
{
    private static Bedrijfsprofiel Profiel() => new()
    {
        Bedrijfsnaam = "Test BV",
        Adres = new Adres { Straat = "Hoofdweg", Huisnummer = "10", Postcode = "3511 AB", Plaats = "Utrecht" },
        KvkNummer = "12345678", BtwNummer = "NL123456789B01", Iban = "NL91 ABNA 0417 1643 00",
    };

    private static readonly Dictionary<TekstSoort, string> Teksten = new()
    {
        [TekstSoort.Betalingsvoorwaarden] = "Betaal vóór {Vervaldatum} onder vermelding van {Betaalreferentie}.",
        [TekstSoort.Afsluittekst] = "Bedankt!",
    };

    [Fact]
    public void Voorbeeldfactuur_geeft_een_pdf_van_een_pagina()
    {
        var invoer = Voorbeeldfactuur.Maak(Profiel(), new Briefpapier(), Teksten);

        var pdf = FactuurPdf.Genereer(invoer);

        Assert.Equal("%PDF"u8.ToArray(), pdf[..4]);
        Assert.Single(FactuurPdf.GenereerAfbeeldingen(invoer));
    }

    [Fact]
    public void Veel_regels_lopen_door_op_volgende_paginas()
    {
        var invoer = Voorbeeldfactuur.Maak(Profiel(), new Briefpapier(), Teksten);
        invoer.Factuur.Regels = Enumerable.Range(1, 80)
            .Select(i => new Factuurregel { Volgorde = i, Omschrijving = $"Regel {i}", Aantal = 1, PrijsExclBtw = 10m, BtwPercentage = 21m })
            .ToList();

        Assert.True(FactuurPdf.GenereerAfbeeldingen(invoer).Count > 1);
    }

    [Fact]
    public void Afbeelding_als_briefpapier_en_logo_worden_verwerkt()
    {
        var png = FactuurPdf.GenereerAfbeeldingen(Voorbeeldfactuur.Maak(Profiel(), new Briefpapier(), Teksten))[0];
        var briefpapier = new Briefpapier { AchtergrondSoort = AchtergrondSoort.Afbeelding, Achtergrond = png, Logo = png };

        var pdf = FactuurPdf.Genereer(Voorbeeldfactuur.Maak(Profiel(), briefpapier, Teksten));

        Assert.True(pdf.Length > png.Length);
    }

    [Fact]
    public void Ontbrekend_lettertype_valt_terug_op_reserve()
    {
        var briefpapier = new Briefpapier { Lettertype = "Bestaat Niet 123" };
        var pdf = FactuurPdf.Genereer(Voorbeeldfactuur.Maak(Profiel(), briefpapier, Teksten));
        Assert.Equal("%PDF"u8.ToArray(), pdf[..4]);
    }

    [Fact]
    public void Herinnering_geeft_een_pdf()
    {
        var factuur = Voorbeeldfactuur.Maak(Profiel(), new Briefpapier(), Teksten).Factuur;
        var teksten = new Dictionary<TekstSoort, string>
        {
            [TekstSoort.Herinnering1Tekst] = "Factuur {Factuurnummer} van {TotaalInclBtw} is nog niet betaald. Betaal binnen {Termijn} dagen.",
        };
        var invoer = new HerinneringDocumentInvoer(factuur, new Herinnering { Niveau = 1, Datum = new(2026, 11, 20), BetalingstermijnDagen = 7 },
            123.45m, Profiel(), new Briefpapier(), teksten, 1001);

        var pdf = FactuurPdf.GenereerHerinnering(invoer);

        Assert.Equal("%PDF"u8.ToArray(), pdf[..4]);
        var map = Path.Combine(Path.GetTempPath(), "FactuurWizardTest");
        Directory.CreateDirectory(map);
        File.WriteAllBytes(Path.Combine(map, "herinnering.png"), FactuurPdf.GenereerHerinneringAfbeeldingen(invoer, 110)[0]);
    }

    [Fact]
    public void Klassieke_indeling_geeft_een_pdf_van_een_pagina()
    {
        var png = FactuurPdf.GenereerAfbeeldingen(Voorbeeldfactuur.Maak(Profiel(), new Briefpapier(), Teksten))[0];
        var briefpapier = new Briefpapier { Indeling = BriefIndeling.Klassiek, Logo = png, LogoBreedteMm = 30 };

        // Eén tarief en alleen aantallen van 1: dan volstaan de kolommen omschrijving en totaal.
        var invoer = Voorbeeldfactuur.Maak(Profiel(), briefpapier, Teksten);
        invoer.Factuur.Regels =
        [
            new() { Volgorde = 1, Omschrijving = "Uitgevoerde werkzaamheden op 1 december\nRiool ontstopt", Aantal = 1, PrijsExclBtw = 150m, BtwPercentage = 21m },
        ];
        Assert.Single(FactuurPdf.GenereerAfbeeldingen(invoer));

        // Met de voorbeeldregels (verschillende tarieven en aantallen) en als creditfactuur.
        var credit = Voorbeeldfactuur.Maak(Profiel(), briefpapier, Teksten);
        credit.Factuur.Soort = FactuurSoort.Creditfactuur;
        Assert.Single(FactuurPdf.GenereerAfbeeldingen(credit));

        var map = Path.Combine(Path.GetTempPath(), "FactuurWizardTest");
        Directory.CreateDirectory(map);
        File.WriteAllBytes(Path.Combine(map, "klassiek.png"), FactuurPdf.GenereerAfbeeldingen(invoer, 110)[0]);
        File.WriteAllBytes(Path.Combine(map, "klassiek-credit.png"), FactuurPdf.GenereerAfbeeldingen(credit, 110)[0]);
    }

    /// <summary>Schrijft een voorbeeld naar de tijdelijke map, om de opmaak te kunnen bekijken.</summary>
    [Fact]
    public void Voorbeeld_naar_tijdelijke_map()
    {
        var map = Path.Combine(Path.GetTempPath(), "FactuurWizardTest");
        Directory.CreateDirectory(map);
        var invoer = Voorbeeldfactuur.Maak(Profiel(), new Briefpapier(), Teksten);
        File.WriteAllBytes(Path.Combine(map, "voorbeeld.pdf"), FactuurPdf.Genereer(invoer));
        File.WriteAllBytes(Path.Combine(map, "voorbeeld.png"), FactuurPdf.GenereerAfbeeldingen(invoer, 110)[0]);
    }
}
