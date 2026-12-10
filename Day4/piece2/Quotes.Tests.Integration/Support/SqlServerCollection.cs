namespace Quotes.Tests.Integration.Support;

// Tells xUnit to create one SqlServerFixture and share it with every test class marked
// [Collection(SqlServerCollection.Name)]. Tests in one collection run one after another.
[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "SqlServer";
}
