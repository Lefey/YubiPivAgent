using System.Resources;
using System.Globalization;
internal sealed partial class Dashboard {
    static readonly ResourceManager ru=new ResourceManager("YubiPivAgent.UiRu",typeof(Dashboard).Assembly);
    static readonly ResourceManager en=new ResourceManager("YubiPivAgent.UiEn",typeof(Dashboard).Assembly);
    internal static string Local(string id)=>(Pref.Language==1?en:ru).GetString(id,CultureInfo.InvariantCulture)??throw new MissingManifestResourceException(id);
}
