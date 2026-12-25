using System.Globalization;

namespace MapsDemo;

/// <summary>A place to stop at. <paramref name="Meters"/> and <paramref name="Minutes"/>: the way to it from the stop before.</summary>
public record Stop(string Key, string Name, string About, double Latitude, double Longitude, int Meters, int Minutes, string PhotoBy)
{
    public string Photo => Asset($"{Key}.jpg");

    public string Pin => Asset($"pin-{Key}.png");

    /// <summary>The number of the pin alone, in the same place of a picture of the same size.</summary>
    public string Badge => Asset($"badge-{Key}.png");

    /// <summary>The pictures ship inside the app.</summary>
    private static string Asset(string file) => $"resource://Assets.{file}?assembly={typeof(Stop).Assembly.GetName().Name}";
}

/// <summary>The walk: its stops and the streets between them.</summary>
public static class Walk
{
    public static readonly Stop[] Stops =
    [
        new("comercio", "Praça do Comércio", "The riverfront square where the royal palace stood until the 1755 earthquake.",
            38.70757, -9.13641, 0, 0, "Berthold Werner, CC BY-SA 4.0"),
        new("se", "Sé de Lisboa", "The city's cathedral, begun in 1147. Tram 28 squeezes past its door.",
            38.70985, -9.13305, 590, 8, "amaianos, CC BY 2.0"),
        new("sol", "Portas do Sol", "A terrace over the red roofs of Alfama, all the way down to the Tagus.",
            38.71235, -9.13010, 520, 7, "Sonse, CC BY 2.0"),
        new("castelo", "Castelo de São Jorge", "The Moorish hilltop castle. Walk the walls for the widest view in town.",
            38.71290, -9.13347, 510, 7, "Berthold Werner, CC BY-SA 4.0"),
        new("justa", "Elevador de Santa Justa", "An iron lift from 1902 that carries you from Baixa up to Chiado.",
            38.71213, -9.13940, 980, 13, "Diego Delso, delso.photo, CC BY-SA 4.0"),
        new("carmo", "Convento do Carmo", "A Gothic church left without its roof by the earthquake. Now a museum under open sky.",
            38.71203, -9.14055, 140, 2, "Mogadir, CC BY-SA 3.0"),
        new("alcantara", "São Pedro de Alcântara", "A garden balcony facing the castle. Come for the sunset.",
            38.71520, -9.14435, 580, 8, "Ingo Mehling, CC BY-SA 4.0"),
    ];

    public static readonly string Summary =
        $"{Stops.Length} stops, {(Stops.Sum(s => s.Meters) / 1000.0).ToString("0.0", CultureInfo.InvariantCulture)} km, {Stops.Sum(s => s.Minutes)} min of walking";

    public static readonly (double Latitude, double Longitude)[] Route = Decode(
        """
        oagkFlmwv@?@AB?@GCPYYG[GMAMC[GYGCQCOAEG@ODGBEBC??CACAECIEKAGCGCOO_AAE?E?C?M?IAaBC?KDAI?AiA\A????A???ELkEAA@GL}AEAQC_@GGCGC[D@?Gj@CACAEA?AEJOFIBAW???M?????A???A???????@???@?????L??@VWOCCIM?EAWEk@AI?QCSASAS@I?G@U@GAAEAA?AA?BAAEQC@A??A?CA?I]AE?CC@A@Ke@Kc@AEIYCECECKMSOWEG@A@AIQYW[SOEGCA?g@DCA_@AQGC??ESGEDCAOCECW[IKA?@AAKDGMQCDABCEEHWBC@GFCEAAFIGHy@fAGHCF?@A@?@RHGDPL@?OZQX]CBFB@PRHRRPNPVh@LXDJA@ABAB?B?BLx@Jl@DP@FA@AB?BFn@?@?NKFM@a@BMCMIKGICICc@TYPOPQP`@dAa@eAPQNQXQb@UHBHBJFLHLB`@CLAJG?O?AGo@?C@C@A??B?@@@BBJD^BBl@CDAfALMx@CXEr@E`AM`@[p@GDMP_@JKDANS^EFUd@k@hACAABCNBf@OD@D?FQ@?DTCAf@GRAB?J@@?@@H@B?@RnAWF?@?B@B@F?@N`APdA?B?B@@?B@B?BPdAN~@@NBLN~@NdA@B?D@F@@@D??C@@J@H@D@D??A@@FDA?BJl@?BI??H?HD?D??B@VDb@ALZdABF[Pm@\C@OFGL]Ri@|@c@l@Pf@e@l@y@~@l@rAC@@@A@?@A@?B?B?BH~@@B?B?DABA@s@d@MHA@??A?kBdASJE@EBIBI?KFC@C@IDIDECCAMEWKk@ZEBw@`@??
        """);

    /// <summary>The streets from each stop to the next one.</summary>
    public static readonly (double Latitude, double Longitude)[][] Legs = Split();

    private static (double Latitude, double Longitude)[][] Split()
    {
        var legs = new List<(double, double)[]>();
        var from = 0;
        for (var i = 1; i < Stops.Length; i++)
        {
            var to = i == Stops.Length - 1
                ? Route.Length - 1
                : Enumerable.Range(from + 1, Route.Length - from - 1).MinBy(p => Distance(Route[p], Stops[i]));
            legs.Add(Route[from..(to + 1)]);
            from = to;
        }

        return legs.ToArray();
    }

    private static double Distance((double Latitude, double Longitude) point, Stop stop)
    {
        var north = point.Latitude - stop.Latitude;
        var east = (point.Longitude - stop.Longitude) * Math.Cos(stop.Latitude * Math.PI / 180);
        return north * north + east * east;
    }

    /// <summary>Reads Google's encoded polyline format, 5 decimals.</summary>
    private static (double Latitude, double Longitude)[] Decode(string line)
    {
        var points = new List<(double, double)>();
        int at = 0, latitude = 0, longitude = 0;
        while (at < line.Length)
        {
            latitude += Next();
            longitude += Next();
            points.Add((latitude / 1e5, longitude / 1e5));
        }

        return points.ToArray();

        int Next()
        {
            int value = 0, shift = 0, part;
            do
            {
                part = line[at++] - 63;
                value |= (part & 31) << shift;
                shift += 5;
            } while (part >= 32);

            return (value & 1) != 0 ? ~(value >> 1) : value >> 1;
        }
    }
}
