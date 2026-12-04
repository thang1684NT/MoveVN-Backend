using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace MoveVN.Infrastructure.Persistence;

// Models must not retain a converter from another encryption service (including tests).
public sealed class ProtectedModelCacheKeyFactory : IModelCacheKeyFactory
{
    public object Create(DbContext context, bool designTime) => context is AppDbContext app
        ? (context.GetType(), app.EncryptionModelIdentity, designTime) : (object)(context.GetType(), designTime);
    public object Create(DbContext context) => Create(context, false);
}
