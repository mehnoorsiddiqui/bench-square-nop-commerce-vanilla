using System.Net;
using Moq;
using Nop.Core;
using Nop.Plugin.Payments.Square.Services;
using Nop.Services.Configuration;
using Nop.Services.Logging;
using NUnit.Framework;
using Square.Models;

namespace Nop.Plugin.Payments.Square.Tests;

[TestFixture]
public class SquareCardServiceTests
{
    [Test]
    public async Task SavedCards_ShowsEnabledCardsWithBrand()
    {
        var square = new StubSquare().Respond("GET /v2/customers/C1", new RetrieveCustomerResponse.Builder()
            .Customer(new Customer.Builder()
                .Id("C1")
                .Cards(
                [
                    new Card.Builder().Id("ccof:1").CardBrand("VISA").CardType("CREDIT").Last4("1111").ExpMonth(12).ExpYear(2030).Enabled(true).Build(),
                    new Card.Builder().Id("ccof:2").CardBrand("MASTERCARD").CardType("DEBIT").Last4("4444").ExpMonth(1).ExpYear(2029).Enabled(false).Build()
                ])
                .Build())
            .Build());

        var cards = await new SquareCardService(square).GetSavedCardsAsync("C1", 1);

        Assert.That(cards, Has.Count.EqualTo(1));
        Assert.That(cards[0].Brand, Is.EqualTo("Visa"));
        Assert.That(cards[0].CardType, Is.EqualTo("Credit"));
        Assert.That(cards[0].Last4, Is.EqualTo("1111"));
    }
}

[TestFixture]
public class LegacyTransactionServiceTests
{
    [Test]
    public async Task RefundableBalance_SubtractsApprovedRefunds()
    {
        var square = new StubSquare().Respond("GET /v2/locations/L1/transactions/T1", new RetrieveTransactionResponse.Builder()
            .Transaction(new Transaction.Builder()
                .Id("T1")
                .LocationId("L1")
                .Tenders([new Tender.Builder("CARD").Id("TND1").AmountMoney(new Money(10000, "USD")).Build()])
                .Refunds(
                [
                    new Refund("R1", "L1", "TND1", "damaged", new Money(2500, "USD"), "APPROVED"),
                    new Refund("R2", "L1", "TND1", "duplicate", new Money(1000, "USD"), "REJECTED")
                ])
                .Build())
            .Build());

        var balances = await new LegacyTransactionService(square).GetRefundableBalancesAsync(new LegacyTransactionReference("L1", "T1"), 1);

        Assert.That(balances.Single().Refundable, Is.EqualTo(7500));
    }

    [Test]
    public void Reference_RoundTrips()
    {
        Assert.That(LegacyTransactionReference.TryParse("legacy:L1:T1", out var reference), Is.True);
        Assert.That(reference, Is.EqualTo(new LegacyTransactionReference("L1", "T1")));
        Assert.That(LegacyTransactionReference.TryParse("pay_123", out _), Is.False);
    }
}

[TestFixture]
public class SquareInventoryServiceTests
{
    [Test]
    public async Task AdjustStock_SendsAnAdjustmentAtTheLocation()
    {
        var square = new StubSquare().Respond("POST /v2/inventory/changes/batch-create", new BatchChangeInventoryResponse.Builder().Build());

        await new SquareInventoryService(square).AdjustStockAsync("VAR1", "L1", 5, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), 1);

        var change = square.RequestBody<BatchChangeInventoryRequest>("POST /v2/inventory/changes/batch-create").Changes!.Single();
        Assert.That(change.Type, Is.EqualTo("ADJUSTMENT"));
        Assert.That(change.Adjustment!.LocationId, Is.EqualTo("L1"));
        Assert.That(change.Adjustment.FromState, Is.EqualTo("NONE"));
        Assert.That(change.Adjustment.ToState, Is.EqualTo("IN_STOCK"));
        Assert.That(change.Adjustment.Quantity, Is.EqualTo("5"));
    }
}

[TestFixture]
public class SquareCatalogServiceTests
{
    [Test]
    public async Task UpsertProduct_PublishesTheItemOnline()
    {
        var square = new StubSquare().Respond("POST /v2/catalog/object", new UpsertCatalogObjectResponse.Builder()
            .IdMappings(
            [
                new CatalogIdMapping.Builder().ClientObjectId("#item-5").ObjectId("ITEM5").Build(),
                new CatalogIdMapping.Builder().ClientObjectId("#variation-5").ObjectId("VAR5").Build()
            ])
            .Build());

        var result = await new SquareCatalogService(square).UpsertProductAsync(new CatalogProductInfo(5, "Store", "SKU5", "Lamp", "Regular",
            1999, "USD", Published: true, IsDownload: false, UpdatedOnUtc: new DateTime(2026, 1, 1)), 1);

        Assert.That(result, Is.EqualTo(new CatalogSyncResult("ITEM5", "VAR5")));
        var item = square.RequestBody<UpsertCatalogObjectRequest>("POST /v2/catalog/object").MObject;
        Assert.That(item.ItemData!.AvailableOnline, Is.True);
        Assert.That(item.ItemData.ProductType, Is.EqualTo("REGULAR"));
        Assert.That(item.ItemData.Variations!.Single().ItemVariationData!.PricingType, Is.EqualTo("FIXED_PRICING"));
    }
}

[TestFixture]
public class SquarePaymentManagerTests
{
    [Test]
    public async Task CreatePayment_DeclinedCard_ReturnsPlainMessage()
    {
        var square = new StubSquare().Respond("POST /v2/payments", new CreatePaymentResponse.Builder()
            .Errors([new Error("PAYMENT_METHOD_ERROR", "CARD_DECLINED", "Authorization error")])
            .Build(), HttpStatusCode.PaymentRequired);
        var manager = new SquarePaymentManager(square, new Mock<ILogger>().Object, new Mock<ISettingService>().Object, new Mock<IWorkContext>().Object, null);

        var (payment, error) = await manager.CreatePaymentAsync(new CreatePaymentRequest.Builder("cnon:card", "key")
            .AmountMoney(new Money(100, "USD"))
            .Build(), 1);

        Assert.That(payment, Is.Null);
        Assert.That(error, Is.EqualTo("The card was declined. Please use a different card."));
    }
}
