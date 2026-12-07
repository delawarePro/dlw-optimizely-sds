namespace Alloy.Infrastructure.LocalDb.Databases;

public class CmsDatabaseInfo : AbstractDatabaseInfo
{
    public override string ConnectionStringId
        => "EPiServerDB";

    public CmsDatabaseInfo(IConfiguration configuration) : base(configuration)
    {
    }
}