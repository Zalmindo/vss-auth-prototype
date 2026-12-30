using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using VSSAuthPrototype.Data;

#nullable disable

namespace VSSAuthPrototype.Migrations
{
    [DbContext(typeof(ApplicationDbContext))]
    [Migration("20261230010000_AddBillingEntitlements")]
    partial class AddBillingEntitlements
    {
        protected override void BuildTargetModel(ModelBuilder modelBuilder)
        {
        }
    }
}
