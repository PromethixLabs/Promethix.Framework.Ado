using Microsoft.Data.SqlClient;
using System.Data;
using Microsoft.Extensions.DependencyInjection;
using Promethix.Framework.Ado.Interfaces;
using Promethix.Framework.Ado.Tests.DependencyInjection;
using Promethix.Framework.Ado.Tests.TestSupport.DataAccess.Mssql;
using Promethix.Framework.Ado.Tests.TestSupport.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Promethix.Framework.Ado.Tests.IntegrationTests
{
    /// <summary>
    /// These tests have a dependency on a local SQL Server instance.
    /// Therefore are not configured to run on CI.
    /// </summary>
    [TestClass]
    public class AdoScopeMssqlTests
    {
        private readonly ISimpleMssqlTestRepository simpleTestRepository;

        private readonly IAdoScopeFactory adoScopeFactory;

        private readonly IAmbientAdoContextLocator locator;

        public AdoScopeMssqlTests()
        {
            var services = new ServiceCollection();
            services.AddIntegrationDependencyInjectionHybridExample();
            var container = services.BuildServiceProvider();

            locator = container.GetRequiredService<IAmbientAdoContextLocator>();
            simpleTestRepository = container.GetService<ISimpleMssqlTestRepository>() ?? throw new InvalidOperationException("Could not create test repository");
            adoScopeFactory = container.GetService<IAdoScopeFactory>() ?? throw new InvalidOperationException("Could not create ado scope factory");
        }

        [TestInitialize]
        public void TestInitialize()
        {
            using IAdoScope adoScope = adoScopeFactory.Create();
            simpleTestRepository.DeleteAll();
        }

        [TestCategory("IntegrationTests"), TestMethod]
        public void SequentialDeclarationsBulkCopyWithFreshTransaction()
        {
            using var first = adoScopeFactory.Create();
            var firstContext = locator.GetContext<MssqlContextExample3>();
            var firstConnection = firstContext.Connection;
            var firstTransaction = firstContext.Transaction;
            Assert.AreSame(firstConnection, firstTransaction.Connection);
            first.Complete();

            using var second = adoScopeFactory.Create();
            var secondContext = locator.GetContext<MssqlContextExample3>();
            var connection = (SqlConnection)secondContext.Connection;
            var transaction = (SqlTransaction)secondContext.Transaction;
            Assert.AreNotSame(firstTransaction, transaction);
            Assert.AreSame(connection, transaction.Connection);
            Assert.AreEqual(ConnectionState.Open, firstConnection.State);

            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "CREATE TABLE #BulkRows (Value int)";
            command.ExecuteNonQuery();
            using var rows = new DataTable();
            rows.Columns.Add("Value", typeof(int));
            rows.Rows.Add(42);
            using var bulkCopy = new SqlBulkCopy(connection, SqlBulkCopyOptions.Default, transaction)
            {
                DestinationTableName = "#BulkRows"
            };
            bulkCopy.WriteToServer(rows);
            command.CommandText = "SELECT Value FROM #BulkRows";
            Assert.AreEqual(42, command.ExecuteScalar());
            second.Complete();
        }

        [TestCategory("IntegrationTests"), TestMethod]
        public void MssqlAdoScopeBasicReadRecordsTest()
        {
            using IAdoScope adoScope = adoScopeFactory.Create();
            Assert.IsFalse(simpleTestRepository.GetEntities().Any());
            adoScope.Complete();
        }

        [TestCategory("IntegrationTests"), TestMethod]
        public void MssqlAdoScopeBasicReadRecordsNullTransactionTest()
        {
            using IAdoScope adoScope = adoScopeFactory.Create();
            Assert.IsFalse(simpleTestRepository.GetEntitiesNullTransaction().Any());
            adoScope.Complete();
        }

        [TestCategory("IntegrationTests"), TestMethod]
        public void MssqlAdoScopeBasicTest()
        {

            using (IAdoScope adoScope = adoScopeFactory.CreateWithDistributedTransaction())
            {
                // Create a test entity
                var newTestEntity = new TestEntity { Name = "CreateTest", Description = "Test Description", Quantity = 1 };

                // Call our repository to add the entity
                simpleTestRepository.Add(newTestEntity);
                simpleTestRepository.AddWithDifferentContext(newTestEntity);

                // Complete data related work
                adoScope.Complete();
            }

            using (IAdoScope adoScope = adoScopeFactory.Create())
            {
                Assert.IsNotNull(simpleTestRepository.GetEntityByName("CreateTest"));
            }
        }

        [TestCategory("IntegrationTests"), TestMethod]
        public void MssqlAdoScopeDistributedTest()
        {
            int recordCountBefore = GetRecordCountFirstContext();

            using (IAdoScope adoScope1 = adoScopeFactory.CreateWithDistributedTransaction())
            {
                // Create a test entity
                var newTestEntity = new TestEntity { Name = "CreateTest", Description = "Test Description", Quantity = 1 };

                try
                {
                    // Call our repository to add the entity
                    simpleTestRepository.Add(newTestEntity);
                    simpleTestRepository.AddWithDifferentContext(newTestEntity);
                    simpleTestRepository.DivideByZero();

                    // Complete data related work
                    adoScope1.Complete();
                }
                catch
                {
                    // Do nothing. We expect this to fail.
                    adoScope1.Dispose();
                }
            }

            // If our distributed transaction has worked correctly, we shouldn't have additional records in the database.
            Assert.AreEqual(recordCountBefore, GetRecordCountFirstContext());
        }

        private int GetRecordCountFirstContext()
        {
            using IAdoScope adoScope = adoScopeFactory.Create();
            return simpleTestRepository.GetEntityCount();
        }
    }
}
