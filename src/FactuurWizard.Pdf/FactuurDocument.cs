using FactuurWizard.Core.Model;
using FactuurWizard.Core.Services;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace FactuurWizard.Pdf;

/// <summary>
/// Alles wat nodig is om een factuur op te maken.
/// </summary>
public sealed record FactuurDocumentInvoer(
    Factuur Factuur,
    Bedrijfsprofiel Profiel,
    Briefpapier Briefpapier,
    IReadOnlyDictionary<TekstSoort, string> Teksten,
    int? Klantnummer = null,
    string? OrigineelFactuurnummer = null,
    string? Watermerk = null);

/// <summary>
/// Alles wat nodig is om een betalingsherinnering op te maken.
/// </summary>
public sealed record HerinneringDocumentInvoer(
    Factuur Factuur,
    Herinnering Herinnering,
    decimal OpenstaandBedrag,
    Bedrijfsprofiel Profiel,
    Briefpapier Briefpapier,
    IReadOnlyDictionary<TekstSoort, string> Teksten,
    int? Klantnummer = null);

public static class FactuurPdf
{
    static FactuurPdf()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        // Het lettertype wordt gekozen uit de lettertypen die op de pc van de gebruiker staan.
        QuestPDF.Settings.UseSystemFonts = true;
        // Is het gekozen lettertype later verwijderd, dan valt de opmaak terug op een reservelettertype.
        QuestPDF.Settings.ThrowOnMissingFontFamilies = false;
    }

    /// <summary>Maakt de factuur als PDF (A4). Een concept krijgt automatisch het watermerk "CONCEPT".</summary>
    public static byte[] Genereer(FactuurDocumentInvoer invoer) => new FactuurDocument(MetWatermerk(invoer)).GeneratePdf();

    /// <summary>Maakt per pagina een PNG-afbeelding, bijvoorbeeld voor een voorbeeldweergave.</summary>
    public static IReadOnlyList<byte[]> GenereerAfbeeldingen(FactuurDocumentInvoer invoer, int dpi = 96) =>
        new FactuurDocument(MetWatermerk(invoer)).GenerateImages(new ImageGenerationSettings { RasterDpi = dpi }).ToList();

    public static byte[] GenereerHerinnering(HerinneringDocumentInvoer invoer) => new HerinneringDocument(invoer).GeneratePdf();

    public static IReadOnlyList<byte[]> GenereerHerinneringAfbeeldingen(HerinneringDocumentInvoer invoer, int dpi = 96) =>
        new HerinneringDocument(invoer).GenerateImages(new ImageGenerationSettings { RasterDpi = dpi }).ToList();

    private static FactuurDocumentInvoer MetWatermerk(FactuurDocumentInvoer invoer) =>
        invoer.Watermerk is null && invoer.Factuur.Status == FactuurStatus.Concept ? invoer with { Watermerk = "CONCEPT" } : invoer;
}

internal sealed class FactuurDocument(FactuurDocumentInvoer invoer)
    : Briefopmaak(invoer.Factuur, invoer.Profiel, invoer.Briefpapier, invoer.Teksten, invoer.Watermerk)
{
    private readonly FactuurTotalen _totalen = FactuurBerekening.Bereken(invoer.Factuur.Regels);

    private bool IsCredit => F.Soort == FactuurSoort.Creditfactuur;

    private bool Kor => Definitief
        ? F.KorToegepast
        : F.Regels.All(r => r.BtwPercentage == 0) && Profiel.KorVanToepassing(F.Factuurdatum);

    public override DocumentMetadata GetMetadata() => new()
    {
        Title = $"{(IsCredit ? "Creditfactuur" : "Factuur")} {F.Factuurnummer}".Trim(),
        Author = Leverancier.Naam,
        Creator = "FactuurWizard",
    };

    protected override IEnumerable<(string Label, string Waarde)> Kenmerken()
    {
        yield return (IsCredit ? "Creditfactuurnummer" : "Factuurnummer", F.Factuurnummer ?? "(concept)");
        yield return ("Factuurdatum", Datum(F.Factuurdatum));
        if (!IsCredit)
            yield return ("Vervaldatum", Datum(F.Vervaldatum));
        if (F.Leverdatum is { } van)
            yield return ("Leverdatum", F.LeverperiodeEind is { } tot ? $"{Datum(van)} t/m {Datum(tot)}" : Datum(van));
        if (invoer.Klantnummer is { } klantnummer)
            yield return ("Klantnummer", klantnummer.ToString());
        if (Klant.BtwNummer.Length > 0)
            yield return ("Uw btw-nummer", Klant.BtwNummer);
    }

    protected override void Inhoud(ColumnDescriptor col)
    {
        // De klassieke indeling heeft geen kop "Factuur"; een creditfactuur moet wel als zodanig herkenbaar zijn.
        if (!Klassiek || IsCredit)
            Titel(col, IsCredit ? "Creditfactuur" : "Factuur");
        if (IsCredit && invoer.OrigineelFactuurnummer is { } origineel)
            col.Item().Text($"Creditering van factuur {origineel}").FontColor(Gedempt);

        if (Klassiek)
            col.Item().Element(KlassiekeRegeltabel);
        else
        {
            col.Item().PaddingTop(8).Element(Regeltabel);
            col.Item().AlignRight().Width(85, Unit.Millimetre).PaddingTop(6).Element(Totalen);
        }

        if (Kor)
            col.Item().PaddingTop(6).Text("Vrijgesteld van btw op grond van de kleineondernemersregeling (KOR).").Italic();

        if (F.Opmerking.Trim().Length > 0)
            col.Item().PaddingTop(10).Text(F.Opmerking.Trim());

        var waarden = Plaatshouders.VoorFactuur(F, Profiel);
        var voorwaarden = IsCredit
            ? "Het creditbedrag wordt met u verrekend of aan u terugbetaald."
            : Plaatshouders.Vul(Tekst(TekstSoort.Betalingsvoorwaarden), waarden);
        if (voorwaarden.Length > 0)
            col.Item().PaddingTop(12).Text(voorwaarden);

        var afsluiting = Plaatshouders.Vul(Tekst(TekstSoort.Afsluittekst), waarden);
        if (afsluiting.Length > 0)
            col.Item().PaddingTop(6).Text(afsluiting);

        var algemeen = Tekst(TekstSoort.AlgemeneVoorwaarden);
        if (algemeen.Length > 0)
            col.Item().PaddingTop(14).Text(algemeen).FontSize(7).FontColor(Gedempt);
    }

    private void Regeltabel(IContainer container)
    {
        var metArtikelnummer = F.Regels.Any(r => r.Artikelnummer.Length > 0);
        var regels = F.Regels.OrderBy(r => r.Volgorde).ToList();

        container.Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                if (metArtikelnummer)
                    c.ConstantColumn(16, Unit.Millimetre);
                c.RelativeColumn();
                c.ConstantColumn(15, Unit.Millimetre);
                c.ConstantColumn(15, Unit.Millimetre);
                c.ConstantColumn(23, Unit.Millimetre);
                if (!Kor)
                    c.ConstantColumn(12, Unit.Millimetre);
                c.ConstantColumn(25, Unit.Millimetre);
            });

            table.Header(h =>
            {
                if (metArtikelnummer)
                    Kop(h.Cell(), "Art.nr.");
                Kop(h.Cell(), "Omschrijving");
                Kop(h.Cell(), "Aantal", rechts: true);
                Kop(h.Cell(), "Eenheid", inspringen: true);
                Kop(h.Cell(), "Prijs", rechts: true);
                if (!Kor)
                    Kop(h.Cell(), "Btw", rechts: true);
                Kop(h.Cell(), "Bedrag", rechts: true);
            });

            foreach (var r in regels)
            {
                if (metArtikelnummer)
                    Cel(table.Cell()).Text(r.Artikelnummer);
                Cel(table.Cell()).Text(r.Omschrijving);
                Cel(table.Cell()).AlignRight().Text(r.Aantal.ToString("0.##", Nl));
                Cel(table.Cell()).PaddingLeft(6).Text(r.Eenheid);
                Cel(table.Cell()).AlignRight().Text(Prijs(r.PrijsExclBtw));
                if (!Kor)
                    Cel(table.Cell()).AlignRight().Text($"{r.BtwPercentage:0.##}%");
                Cel(table.Cell()).AlignRight().Text(Bedrag(FactuurBerekening.Regelbedrag(r)));
            }
        });

        // Eerst rand en opvulling, dan pas uitlijnen: anders loopt de lijn niet over de volle kolombreedte.
        void Kop(IContainer cel, string tekst, bool rechts = false, bool inspringen = false)
        {
            var c = cel.BorderBottom(1).BorderColor(B.Accentkleur).PaddingVertical(4).PaddingLeft(inspringen ? 6 : 0);
            (rechts ? c.AlignRight() : c).Text(tekst).SemiBold().FontColor(B.Accentkleur);
        }

        static IContainer Cel(IContainer cel) => cel.BorderBottom(0.5f).BorderColor(Lijnkleur).PaddingVertical(4);
    }

    /// <summary>Minimale hoogte van het regelgedeelte in de klassieke indeling, zoals het vak in een Word-factuur.</summary>
    private const float KlassiekVakHoogteMm = 70;

    /// <summary>
    /// Klassieke tabel: één kader met de regels en daaronder subtotaal, btw en totaal. Aantal, prijs en btw-tarief
    /// krijgen alleen een kolom als ze iets toevoegen; anders volstaan omschrijving en bedrag.
    /// </summary>
    private void KlassiekeRegeltabel(IContainer container)
    {
        var regels = F.Regels.OrderBy(r => r.Volgorde).ToList();
        var metArtikelnummer = regels.Any(r => r.Artikelnummer.Length > 0);
        // Bij aantal 1 is de prijs gelijk aan het bedrag; het tarief staat dan bij de btw onder de regels.
        var metAantal = regels.Any(r => r.Aantal != 1);
        var metBtw = !Kor && regels.Select(r => r.BtwPercentage).Distinct().Count() > 1;
        var kolommen = 2 + (metArtikelnummer ? 1 : 0) + (metAantal ? 2 : 0) + (metBtw ? 1 : 0);
        const float lijn = 0.75f;
        var lijnkleur = B.Tekstkleur;

        container.Border(lijn).BorderColor(lijnkleur).Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                if (metArtikelnummer)
                    c.ConstantColumn(18, Unit.Millimetre);
                c.RelativeColumn();
                if (metAantal)
                {
                    c.ConstantColumn(22, Unit.Millimetre);
                    c.ConstantColumn(24, Unit.Millimetre);
                }
                if (metBtw)
                    c.ConstantColumn(13, Unit.Millimetre);
                c.ConstantColumn(28, Unit.Millimetre);
            });

            // Elke kolom behalve de eerste krijgt een lijn links; zo ontstaan de verticale lijnen in het kader.
            IContainer Cel(int kolom, IContainer cel) =>
                (kolom == 0 ? cel : cel.BorderLeft(lijn).BorderColor(lijnkleur)).PaddingHorizontal(5).PaddingVertical(2);

            table.Header(h =>
            {
                var k = 0;
                void Kop(string tekst, bool rechts = false)
                {
                    var c = Cel(k++, h.Cell().BorderBottom(lijn).BorderColor(lijnkleur));
                    (rechts ? c.AlignRight() : c).Text(tekst);
                }
                if (metArtikelnummer)
                    Kop("Art.nr.");
                Kop("Omschrijving");
                if (metAantal)
                {
                    Kop("Aantal", rechts: true);
                    Kop("Prijs", rechts: true);
                }
                if (metBtw)
                    Kop("Btw", rechts: true);
                Kop("Totaal", rechts: true);
            });

            foreach (var r in regels)
            {
                var k = 0;
                if (metArtikelnummer)
                    Cel(k++, table.Cell()).Text(r.Artikelnummer);
                Cel(k++, table.Cell()).Text(r.Omschrijving);
                if (metAantal)
                {
                    Cel(k++, table.Cell()).AlignRight().Text($"{r.Aantal.ToString("0.##", Nl)} {r.Eenheid}".Trim());
                    Cel(k++, table.Cell()).AlignRight().Text(Prijs(r.PrijsExclBtw));
                }
                if (metBtw)
                    Cel(k++, table.Cell()).AlignRight().Text($"{r.BtwPercentage:0.##}%");
                Cel(k, table.Cell()).AlignRight().Text(Bedrag(FactuurBerekening.Regelbedrag(r)));
            }

            // Lege ruimte onder de regels, zodat het vak bij weinig regels niet inklapt (een schatting per tekstregel).
            var tekstregels = regels.Sum(r => 1 + r.Omschrijving.Count(c => c == '\n'));
            var opvulling = KlassiekVakHoogteMm - tekstregels * 5.8f;
            if (opvulling > 0)
                for (var k = 0; k < kolommen; k++)
                    Cel(k, table.Cell()).Height(opvulling, Unit.Millimetre);

            void Totaalregel(string label, decimal bedrag, bool bovenlijn = false, bool groot = false)
            {
                IContainer Rand(IContainer c) => bovenlijn ? c.BorderTop(lijn).BorderColor(lijnkleur) : c;
                var l = Cel(0, Rand(table.Cell().ColumnSpan((uint)kolommen - 1))).Text(label);
                var b = Cel(1, Rand(table.Cell())).AlignRight().Text(Bedrag(bedrag));
                if (groot)
                {
                    l.FontSize(14);
                    b.FontSize(11).SemiBold();
                }
            }

            Totaalregel("Subtotaal", _totalen.TotaalExclBtw, bovenlijn: true);
            if (!Kor)
                foreach (var s in _totalen.PerTarief)
                    Totaalregel(_totalen.PerTarief.Count > 1
                        ? $"BTW {s.Percentage:0.##} % over {Bedrag(s.Grondslag)}"
                        : $"BTW {s.Percentage:0.##} %", s.Btw);
            Totaalregel(IsCredit ? "Totaal te crediteren" : "Totaal", _totalen.TotaalInclBtw, bovenlijn: true, groot: true);
        });
    }

    private void Totalen(IContainer container)
    {
        container.Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.RelativeColumn();
                c.ConstantColumn(28, Unit.Millimetre);
            });

            void Regel(string label, decimal bedrag, bool totaal = false)
            {
                if (totaal)
                {
                    table.Cell().BorderTop(1).BorderColor(B.Accentkleur).PaddingTop(4).Text(label).SemiBold().FontSize(11);
                    table.Cell().BorderTop(1).BorderColor(B.Accentkleur).PaddingTop(4).AlignRight()
                        .Text(Bedrag(bedrag)).SemiBold().FontSize(11);
                    return;
                }
                table.Cell().PaddingVertical(2).Text(label);
                table.Cell().PaddingVertical(2).AlignRight().Text(Bedrag(bedrag));
            }

            Regel("Subtotaal excl. btw", _totalen.TotaalExclBtw);
            if (!Kor)
                foreach (var s in _totalen.PerTarief)
                    Regel($"Btw {s.Percentage:0.##}% over {Bedrag(s.Grondslag)}", s.Btw);
            Regel(IsCredit ? "Totaal te crediteren" : "Totaal te betalen", _totalen.TotaalInclBtw, totaal: true);
        });
    }
}
