using System.Windows.Media;
using System.Windows.Media.Imaging;
using AFMediaBar.Classes.Models;

namespace AFMediaBar.Classes.Services;

public static partial class PanelColorFieldPolicy
{
    // Some players send the sleeve first and the album name on a later snapshot.
    internal readonly record struct CardAlbum(string Artist, string? Title)
    {
        internal static CardAlbum From(MediaSnapshot track) =>
            new(track.Artist, track.LyricsAlbum ?? track.QQAlbumTitle ?? track.KugouSession?.Album);

        internal bool ChangesPalette(CardAlbum next) =>
            this != next && (IsSwiftCredit(Artist) || IsSwiftCredit(next.Artist));
    }

    private static ColorFieldPalette? ProjectEdition(BitmapSource art, CardAlbum album)
    {
        if (!IsSwiftCredit(album.Artist)) return null;
        var edition = SwiftEdition.BySleeve(art) ?? SwiftEdition.ByTitle(album.Title);
        if (edition is null) return null;
        var field = edition.Palette;
        return field with
        {
            IsEdition = true, PrintInk = field.PaperRailInk,
            UsesSilverLight = edition == SwiftEdition.Reputation || edition == SwiftEdition.Folklore ||
                              edition == SwiftEdition.LongPond || edition == SwiftEdition.Paris
        };
    }

    // Match a complete artist credit, including duets. A tribute band with a
    // similar name, or somebody else's album called Red, keeps its own colors.
    private static bool IsSwiftCredit(string? artist)
    {
        if (string.IsNullOrWhiteSpace(artist)) return false;
        if (!artist.Contains("Taylor", StringComparison.OrdinalIgnoreCase) &&
            !artist.Contains("泰") && !artist.Contains("霉霉", StringComparison.Ordinal)) return false;

        foreach (string credit in artist.Split(["/", "&", ",", ";", "、", "，", "×", " feat. ", " ft. ", " (", "（"],
                     StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (credit.Equals("Taylor Swift", StringComparison.OrdinalIgnoreCase) ||
                credit is "泰勒·斯威夫特" or "泰勒斯威夫特" or "泰勒·史薇芙特" or "泰勒絲" or "泰勒丝" or "霉霉")
                return true;
        }
        return false;
    }

    private static Color Rgb(int value) =>
        Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);

    // Keep the motion, backdrop and control geometry shared with the regular
    // card. A contrasting foil color belongs to the fine rail, never a broad wash.
    private static ColorFieldPalette EditionColors(bool light, int paper, int wash, int lyric, int rail)
    {
        var mid = Rgb(paper);
        var glow = Rgb(wash);
        var sung = Rgb(lyric);
        var foil = Rgb(rail);
        var white = Colors.White;
        var black = Colors.Black;
        var face = light ? Mix(sung, black, .28) : Mix(sung, white, .66);
        var end = light ? Mix(mid, glow, .20) : Mix(mid, black, .32);
        var shade = light ? Mix(mid, glow, .60) : Mix(mid, black, .53);
        var palette = BuildFromColor(mid, glow, isLightCover: light, isChromatic: true);
        return palette with
        {
            FieldStart = light ? Mix(mid, white, .39) : Mix(mid, black, .12),
            FieldMid = mid, FieldEnd = end, SeamColor = mid,
            Orb1Core = light ? Mix(mid, white, .90) : glow,
            Orb2Core = light ? glow : Mix(mid, glow, .56), Orb3Core = shade,
            OuterAura = Alpha(glow, 0x44), CardBorder = Alpha(Mix(mid, white, .72), light ? (byte)0x88 : (byte)0x40),
            CardTopSheen = Alpha(Mix(mid, white, .67), 0x44),
            LyricSung = sung, LyricPeak = light ? Mix(sung, black, .40) : Mix(sung, white, .90),
            LyricUnsung = Alpha(face, 0xDA), LyricContext = face, LyricHalo = Alpha(sung, light ? (byte)0x22 : (byte)0x64),
            DockInk = Alpha(face, 0xE4), DockInkStrong = face, DockHover = Alpha(face, 0x22),
            OrbButtonStart = face, OrbButtonEnd = Mix(face, sung, .30),
            OrbButtonInk = light ? white : Mix(mid, black, .65),
            PaperRailInk = foil, ProgressTip = foil, ProgressTail = Alpha(foil, 0xC0), ProgressGlow = Alpha(foil, 0x66)
        };
    }

    // Each reference is nine RGB region averages, row by row. It contains no art,
    // player identifiers or track list. Only initialize this table for this artist.
    private sealed class SwiftEdition(string regions, ColorFieldPalette palette)
    {
        private readonly byte[] _regions = Convert.FromHexString(regions);
        internal ColorFieldPalette Palette { get; } = palette;

        internal static readonly SwiftEdition Debut = new("263A218B7760AB9B784568598C705CCBA58359979FC19A7CAF8667",
            EditionColors(true , 0xB4F3E9, 0x40CDBD, 0x004F54, 0x007A73));
        internal static readonly SwiftEdition Fearless = new("CDB691AC8D62C0A372D8C3A3CBAE89CEB58DDFCCB6E1D1BEDAC8AE",
            EditionColors(true , 0xFFE8A9, 0xFFBF55, 0x743809, 0xB85B08));
        internal static readonly SwiftEdition Platinum = new("6856428C745C7C654A685A4BB7A08F725F4B8F8885D1CCC8746D68",
            EditionColors(false, 0x26252B, 0x625D62, 0xFFE4AB, 0xF7D399));
        internal static readonly SwiftEdition FearlessTV = new("6D4C2A6D4D2A6444257B5C3886663E8F6C3DC1A16BE6CE98D3B77F",
            EditionColors(true , 0xFFDB7E, 0xFFA939, 0x632907, 0xA94408));
        internal static readonly SwiftEdition SpeakNow = new("FCFAFBC0A89FF5EFEBA8557F9B637ECA9FB5A382988B5474B57CA4",
            EditionColors(false, 0x602286, 0x84419F, 0xFDE1FF, 0xEEC4FF));
        internal static readonly SwiftEdition SpeakDeluxe = new("FDFBFBC3A99FF5F0ECC84744B35851DB9A99B27A788A413CCA6D65",
            EditionColors(false, 0x961031, 0xB02945, 0xFFEBEB, 0xFFAEAE));
        internal static readonly SwiftEdition SpeakTV = new("2E1D1E7A5949100F105A3327AE80692A1828311D2D874C756A316D",
            EditionColors(false, 0x341457, 0x823DA8, 0xF2D8FF, 0xE2B9FF));
        internal static readonly SwiftEdition SpeakLive = new("0B0B0C4735350D0C0D201A1C6D4A4F3B34304F23265D2E2F14100F",
            EditionColors(false, 0x440E28, 0xAB2140, 0xFFE3EC, 0xFFB3CA));
        internal static readonly SwiftEdition Red = new("27243B30263E51454B92857857444C7058519770707764607D6457",
            EditionColors(false, 0x9E0A2D, 0xB6203A, 0xFFF1E4, 0xFFD6BF));
        internal static readonly SwiftEdition RedDeluxe = new("7620446F22448E314CA8707174394D8F3A4DAA475D91475BA13D53",
            EditionColors(false, 0x970B3C, 0xB41C45, 0xFFE5EE, 0xFFC7D5));
        internal static readonly SwiftEdition RedTV = new("60513D5424155D4639887161643120826150705B4F845E49816452",
            EditionColors(false, 0x851524, 0xB22A25, 0xFFE9CC, 0xFFD5A3));
        internal static readonly SwiftEdition Polaroid = new("D6C9B8C4A892D4C8B5C6B9ABB8A89CCABDA7CBC6BBC9C3B6C7C3B4",
            EditionColors(true , 0xFFF1DE, 0xD5C3E6, 0x373B5F, 0xA54836));
        internal static readonly SwiftEdition PolaroidDeluxe = new("D5C7B5C3A690CCBFAEA0978F817977968D82C6C0B6CAC0B2CFC6B5",
            EditionColors(true , 0xEAE6DF, 0xB7CAE3, 0x243653, 0x425787));
        internal static readonly SwiftEdition Sky = new("85A2B895A3AC9AB3C49EAFBD8C5E49A1A8AEAFB3B5B09A8BC4A995",
            EditionColors(true , 0xBDE5FF, 0x6FBFFF, 0x054674, 0x066CAE));
        internal static readonly SwiftEdition Reputation = new("F6F6F6A7A7A79C9C9CE5E5E56B6B6BA1A1A1D2D2D27F7F7F656565",
            EditionColors(false, 0x131416, 0x535860, 0xF8FBFF, 0xF3F6FB));
        internal static readonly SwiftEdition Lover = new("C0BDDFD5BBD9F1BDCBF9BDDAA99C9FF2D3D4EEC9DF9CA5B9DED3CF",
            ProjectCloudPink(OklchColor.FromColor(Rgb(0xF4BBDA))));
        internal static readonly SwiftEdition Paris = new("0E0E0E4343431010103232326E6E6E2525251B1B1B7E7E7E191919",
            EditionColors(false, 0x251A24, 0x714158, 0xFFE3EE, 0xFFABC7));
        internal static readonly SwiftEdition Folklore = new("C1C1C1D1D1D1B3B3B3B5B5B5BCBCBC9F9F9F7C7C7C8E8E8E838383",
            EditionColors(true , 0xE9EDEB, 0xB4C4C1, 0x293A38, 0x4B6361));
        internal static readonly SwiftEdition LongPond = new("272727333333393939404040262626343434151515555555707070",
            EditionColors(false, 0x213032, 0x506561, 0xE1F3EB, 0xC0DBD1));
        internal static readonly SwiftEdition Evermore = new("B3B1B1BDB3ADD4D1D2797066775B4D706862624E45351E18402C28",
            EditionColors(false, 0x753020, 0x9C421D, 0xFFDFBB, 0xFDB878));
        internal static readonly SwiftEdition Midnights = new("E1DFDBC8C5C6D8D1CFCEC7C373494A784D4CB5ABAF63383E6C4247",
            EditionColors(false, 0x102D64, 0x2258BE, 0xC9E4FF, 0xFFB879));
        internal static readonly SwiftEdition Dawn = new("3C364A3D374B40415484696474494B794D4B694A5362373D673B41",
            EditionColors(false, 0x2E275E, 0x604FA7, 0xE6DAFF, 0xFFCA9D));
        internal static readonly SwiftEdition Poets = new("D1CEC8BBB7B0CAC7C1C7C4BDB5B0A9B4B0A9E0DED8E6E4DFCFCBC6",
            EditionColors(true , 0xF6F3ED, 0xDACFC0, 0x382F29, 0x735F4D));
        internal static readonly SwiftEdition Anthology = new("332D293C3733332E29322D296A6561332E29322D2957524D322D29",
            EditionColors(false, 0x2D2826, 0x6D5F56, 0xFFF3DC, 0xE9D0AD));
        internal static readonly SwiftEdition Showgirl = new("758E6B606C4C61805D5971416E70387B895B4F6A43566E42757D58",
            EditionColors(false, 0x005453, 0x006C65, 0xFFEDCD, 0xFFA057));
        internal static readonly SwiftEdition Curtain = new("4E1C126929194D171270341C6D30183A160E6720183C18124F2017",
            EditionColors(false, 0x78181B, 0xA9341C, 0xFFE6B7, 0xFFB05A));
        internal static readonly SwiftEdition TrackByTrack = new("BA803F925725AA66299959209E5922B973328C56218C63318F8255",
            EditionColors(true , 0xFFD09A, 0xFF944A, 0x662908, 0x006D70));
        internal static readonly SwiftEdition Acoustic = new("BB93839A6254AD756697635297634FB5826F8C60528F6B5BA19687",
            EditionColors(true , 0xFFD4C7, 0xFF9C8D, 0x742C26, 0x007477));
        internal static readonly SwiftEdition Encore = new("5C1C1C783535370F13620E226641353F0F15430A1D300A161F000B",
            EditionColors(false, 0x78042D, 0xB50F43, 0xFFE3A7, 0xFFB346));
        internal static readonly SwiftEdition PatientZero = new("92837A6D574C665B57AB9B926D544B695C54675D58825C518F746D",
            EditionColors(true , 0xEFDCD2, 0xCF9E8F, 0x592E27, 0x9C413C));
        internal static readonly SwiftEdition Elizabeth = new("81757D91838C94869987787D87787E72667165596453494B574C4E",
            EditionColors(true , 0xE4E1EF, 0xA39BCC, 0x332769, 0x493888));
        internal static readonly SwiftEdition Opalite = new("141D2913161C1924322A2C324C525C23232720222B494B551C242C",
            EditionColors(false, 0x092A4A, 0x0E619D, 0xC4ECFF, 0x88DCFF));
        internal static readonly SwiftEdition ToyStory = new("BF6937D79C4DB76B31C68456C19B6CC390617055565E3E3E775C57",
            EditionColors(true , 0xFFE385, 0xFFA939, 0x433011, 0x115EAD));
        internal static readonly SwiftEdition Christmas = new("EBDFD9B0A9A1756F68D4C2B0B39D899B90838B7772BEA796BAAEA2",
            EditionColors(false, 0x114534, 0x1F6D4B, 0xFFF0DB, 0xFFE1AA));
        internal static readonly SwiftEdition Holiday = new("B2494CB94F4DB34041916A4BBE8B6C9B7045AA7E628D6951BC835E",
            EditionColors(false, 0x990F25, 0xB5252B, 0xFFF1CD, 0xFFDA8A));

        private static readonly SwiftEdition[] Editions =
        [
            Debut, Fearless, Platinum, FearlessTV, SpeakNow, SpeakDeluxe,
            SpeakTV, SpeakLive, Red, RedDeluxe, RedTV, Polaroid,
            PolaroidDeluxe, Sky, Reputation, Lover, Paris, Folklore,
            LongPond, Evermore, Midnights, Dawn, Poets, Anthology,
            Showgirl, Curtain, TrackByTrack, Acoustic, Encore, PatientZero,
            Elizabeth, Opalite, ToyStory, Christmas, Holiday
        ];

        internal static SwiftEdition? ByTitle(string? title)
        {
            if (string.IsNullOrWhiteSpace(title)) return null;
            // Ignore the different brackets and curly apostrophes used by streaming services.
            string key = string.Concat(title.Where(char.IsLetterOrDigit)).ToLowerInvariant();
            return key switch
            {
                "taylorswift" or "taylorswiftbonustrackversion" => Debut,
                "fearless" or "fearlessinternationalversion" => Fearless,
                "fearlessplatinumedition" => Platinum,
                "fearlesstaylorsversion" => FearlessTV,
                "speaknow" => SpeakNow,
                "speaknowdeluxe" or "speaknowdeluxeedition" => SpeakDeluxe,
                "speaknowtaylorsversion" => SpeakTV,
                "speaknowworldtourlive" => SpeakLive,
                "red" => Red,
                "reddeluxe" or "reddeluxeedition" => RedDeluxe,
                "redtaylorsversion" or "redtaylorsversionamessagefromtaylor" => RedTV,
                "1989" => Polaroid,
                "1989deluxe" or "1989deluxeedition" => PolaroidDeluxe,
                "1989taylorsversion" or "1989taylorsversiondeluxe" or "1989taylorsversiondeluxeedition" => Sky,
                "reputation" => Reputation,
                "lover" => Lover,
                "loverlivefromparis" or "loverlivefromparissingle" => Paris,
                "folklore" or "folkloredeluxeversion" => Folklore,
                _ when key.StartsWith("folklorethelongpondstudiosessions", StringComparison.Ordinal) => LongPond,
                "evermore" or "evermoredeluxeversion" => Evermore,
                "midnights" or "midnights3amedition" or "midnights3ameditionvideodeluxe" => Midnights,
                "midnightsthetildawnedition" or "midnightstildawnedition" => Dawn,
                "thetorturedpoetsdepartment" => Poets,
                "thetorturedpoetsdepartmenttheanthology" => Anthology,
                "thelifeofashowgirl" => Showgirl,
                "thelifeofashowgirlalookbehindthecurtain" => Curtain,
                "thelifeofashowgirltrackbytrackversion" => TrackByTrack,
                "thelifeofashowgirlacousticcollection" => Acoustic,
                "thelifeofashowgirltheencore" => Encore,
                "patientzero" or "patientzerosingle" => PatientZero,
                "elizabethtaylor" or "elizabethtaylorsingle" => Elizabeth,
                "opalite" or "opalitesingle" => Opalite,
                "iknewitiknewyoufromtoystory5" or "iknewitiknewyoufromtoystory5single" => ToyStory,
                "christmastreefarm" or "christmastreefarmsingle" => Christmas,
                "thetaylorswiftholidaycollection" or "thetaylorswiftholidaycollectionep" => Holiday,
                _ => null
            };
        }

        // A player may omit the edition, e.g. "1989" for the sky-blue re-recording.
        // Require a close spatial match. No title guesses based on a single dominant hue.
        internal static SwiftEdition? BySleeve(BitmapSource art)
        {
            if (art.PixelWidth < SampleSide || art.PixelHeight < SampleSide) return null;
            Span<byte> regions = stackalloc byte[27];
            try
            {
                var source = DownsampleCover(art);
                if (source.PixelWidth != SampleSide || source.PixelHeight != SampleSide) return null;
                const int side = SampleSide / 3;
                byte[] pixels = new byte[SampleSide * SampleSide * 4];
                source.CopyPixels(pixels, SampleSide * 4, 0);
                int index = 0;
                for (int y = 0; y < SampleSide; y += side)
                for (int x = 0; x < SampleSide; x += side)
                {
                    int red = 0, green = 0, blue = 0;
                    for (int row = y; row < y + side; row++)
                    for (int col = x; col < x + side; col++)
                    {
                        int p = (row * SampleSide + col) * 4;
                        if (pixels[p + 3] < 128) return null;
                        red += pixels[p + 2];
                        green += pixels[p + 1];
                        blue += pixels[p];
                    }
                    regions[index++] = (byte)(red / (side * side));
                    regions[index++] = (byte)(green / (side * side));
                    regions[index++] = (byte)(blue / (side * side));
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException)
            {
                return null;
            }

            // Reference covers of different editions are at least 17 RGB levels
            // apart (RMS). Even a resized deluxe sleeve of the same design is within 5.
            int limit = regions.Length * 8 * 8;
            foreach (var edition in Editions)
            {
                int error = 0;
                for (int i = 0; i < regions.Length && error < limit; i++)
                {
                    int delta = regions[i] - edition._regions[i];
                    error += delta * delta;
                }
                if (error < limit) return edition;
            }
            return null;
        }
    }
}
