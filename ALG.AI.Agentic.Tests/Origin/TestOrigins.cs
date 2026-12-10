using ALG.AI.Agentic.Core;
using MCPClient.API.Services.Origin;

namespace ALG.AI.Agentic.Tests.Origin;

/// <summary>Spec 0014: the seed airport list (as in MCPClient/appsettings.json), for tests.</summary>
internal static class TestOrigins
{
    public const string Seed =
        "ATL=Atlanta;ATW=Appleton;AUS=Austin;BDL=Hartford;BNA=Nashville;BOS=Boston;BUF=Buffalo;BWI=Baltimore;CID=Cedar Rapids;CLE=Cleveland;CLT=Charlotte;CMH=Columbus;CVG=Cincinnati;DCA=Washington DC - Reagan National;DEN=Denver;DFW=Dallas/Fort Worth;DSM=Des Moines;DTW=Detroit-Metro-Wayne Co;EWR=Newark;FLL=Fort Lauderdale;FSD=Sioux Falls;GRR=Grand Rapids;HNL=Hawaii-Honolulu-Oahu;HOU=Houston - Hobby;HRL=Harlingen;IAD=Washington DC - Dulles;IAH=Houston - Intercontinental;IND=Indianapolis;ITO=Hawaii-Hilo-Island of Hawaii;JFK=New York - JFK;KOA=Hawaii-Kona-Island of Hawaii;LAN=Lansing;LAS=Las Vegas;LAX=Los Angeles;LGA=New York - La Guardia;LIH=Hawaii-Kauai;MAF=Midland/Odessa, Texas;MCI=Kansas City-Intl;MCO=Orlando;MDW=Chicago - Midway;MEM=Memphis;MIA=Miami;MKE=Milwaukee;MLI=Moline;MSP=Minneapolis;MSY=New Orleans;OAK=Oakland;OGG=Hawaii-Maui;OKC=Oklahoma City;OMA=Omaha;ORD=Chicago - O'Hare;ORF=Norfolk/Virginia Beach/Chesapeake;PDX=Portland;PHL=Philadelphia;PHX=Phoenix;PIT=Pittsburgh, Pennsylvania;RDU=Raleigh/Durham;RIC=Richmond;ROC=Rochester;SAN=San Diego;SAT=San Antonio;SDF=Louisville;SEA=Seattle;SFO=San Francisco;SGF=Springfield;SJC=San Jose;SLC=Salt Lake City;SMF=Sacramento;STL=St. Louis;TPA=Tampa;TUL=Tulsa";

    public static OriginSettings Settings(bool enabled = true) => new() { Enabled = enabled, Airports = Seed };

    public static OriginCatalog Catalog(bool enabled = true) => new(Settings(enabled));
}
