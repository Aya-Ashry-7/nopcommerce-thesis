using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Nop.Core.Domain.Catalog;
using Nop.Services.Catalog;
using Nop.Services.Security;
using Nop.Services.Stores;
using Nop.Web.Controllers;
using Nop.Web.Factories;
using Nop.Web.Models.Catalog;
using NUnit.Framework;

namespace Nop.Tests.Nop.Web.Tests.Public;

[TestFixture]
public class DeferredProductReviewsTests
{
    [Test]
    public async Task AjaxRequestReturnsThePreparedReviewPartial()
    {
        var product = new Product { Id = 3, Published = true, VisibleIndividually = true, AllowCustomerReviews = true };
        var reviews = new ProductReviewsModel { ProductId = 3 };
        reviews.Items.Add(new ProductReviewModel { Id = 7, Title = "First" });
        reviews.Items.Add(new ProductReviewModel { Id = 6, Title = "Second" });
        var products = new Mock<IProductService>();
        products.Setup(x => x.GetProductByIdAsync(3)).ReturnsAsync(product);
        products.Setup(x => x.ProductIsAvailable(product, null)).Returns(true);
        var acl = new Mock<IAclService>();
        acl.Setup(x => x.AuthorizeAsync(product)).ReturnsAsync(true);
        var stores = new Mock<IStoreMappingService>();
        stores.Setup(x => x.AuthorizeAsync(product)).ReturnsAsync(true);
        var factory = new Mock<IProductModelFactory>();
        factory.Setup(x => x.PrepareProductReviewsModelAsync(product)).ReturnsAsync(reviews);
        var controller = CreateController(products.Object, acl.Object, stores.Object, factory.Object);
        controller.Request.Headers.XRequestedWith = "XMLHttpRequest";

        var result = await controller.LoadProductReviews(3);

        var partial = result.Should().BeOfType<PartialViewResult>().Subject;
        partial.ViewName.Should().Be("_ProductReviews");
        partial.Model.Should().BeSameAs(reviews);
        ((ProductReviewsModel)partial.Model).Items.Select(x => x.Id).Should().Equal(7, 6);
        controller.Response.Headers["X-Product-Reviews"].ToString().Should().Be("1");
        factory.Verify(x => x.PrepareProductReviewsModelAsync(product), Times.Once);
    }

    [Test]
    public async Task InaccessibleProductDoesNotPrepareReviews()
    {
        var product = new Product { Id = 3, Published = true, VisibleIndividually = true, AllowCustomerReviews = true };
        var products = new Mock<IProductService>();
        products.Setup(x => x.GetProductByIdAsync(3)).ReturnsAsync(product);
        var factory = new Mock<IProductModelFactory>();
        var controller = CreateController(products.Object, Mock.Of<IAclService>(), Mock.Of<IStoreMappingService>(), factory.Object);

        var result = await controller.LoadProductReviews(3);

        result.Should().BeOfType<NotFoundResult>();
        factory.Verify(x => x.PrepareProductReviewsModelAsync(It.IsAny<Product>()), Times.Never);
    }

    private static ProductController CreateController(IProductService products, IAclService acl,
        IStoreMappingService stores, IProductModelFactory factory)
    {
        var supplied = new Dictionary<Type, object>
        {
            [typeof(IProductService)] = products,
            [typeof(IAclService)] = acl,
            [typeof(IStoreMappingService)] = stores,
            [typeof(IProductModelFactory)] = factory
        };
        var constructor = typeof(ProductController).GetConstructors().Single();
        var arguments = constructor.GetParameters().Select(parameter =>
        {
            if (supplied.TryGetValue(parameter.ParameterType, out var value))
                return value;
            if (!parameter.ParameterType.IsInterface)
                return Activator.CreateInstance(parameter.ParameterType);
            var mock = Activator.CreateInstance(typeof(Mock<>).MakeGenericType(parameter.ParameterType));
            return mock.GetType().GetProperty("Object", parameter.ParameterType).GetValue(mock);
        }).ToArray();
        var controller = (ProductController)constructor.Invoke(arguments);
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        return controller;
    }
}
