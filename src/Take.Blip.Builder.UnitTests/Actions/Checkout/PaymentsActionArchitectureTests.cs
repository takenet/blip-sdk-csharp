using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Lime.Protocol;
using NSubstitute;
using Shouldly;
using SimpleInjector;
using Take.Blip.Builder.Actions;
using Take.Blip.Builder.Actions.Checkout;
using Take.Blip.Builder.Actions.ProcessHttp;
using Take.Blip.Builder.Hosting;
using Take.Blip.Builder.Utils;
using Take.Blip.Client;
using Take.Blip.Client.Extensions.Bucket;
using Take.Blip.Client.Extensions.Builder.Checkout;
using Takenet.Iris.Messaging.Payment;
using Xunit;

namespace Take.Blip.Builder.UnitTests.Actions.Checkout
{
    public class PaymentsActionArchitectureTests : FlowManagerTestsBase
    {
        private const BindingFlags ALL_MEMBERS =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        private static readonly string[] ForbiddenTypeNames =
        {
            "HttpClient",
            "IHttpClientFactory",
            "HttpMessageHandler"
        };

        private static readonly Type[] ForbiddenTypes =
        {
            typeof(IHttpClient),
            typeof(IBucketExtension),
            typeof(ProcessHttpAction)
        };

        private static readonly string[] ForbiddenConstantFragments = { "/buckets", "http://", "https://" };

        public static IEnumerable<object[]> PaymentTypes()
        {
            return GetPaymentTypes().Select(t => new object[] { t.FullName });
        }

        [Theory]
        [MemberData(nameof(PaymentTypes))]
        public void PaymentTypeShouldNotDependOnHttpOrBuckets(string typeName)
        {
            // Arrange
            var type = GetPaymentTypes().Single(t => t.FullName == typeName);

            // Act
            var dependencies = new List<Type>();
            dependencies.AddRange(type.GetFields(ALL_MEMBERS).Select(f => f.FieldType));
            dependencies.AddRange(type.GetProperties(ALL_MEMBERS).Select(p => p.PropertyType));
            foreach (var constructor in type.GetConstructors(ALL_MEMBERS))
            {
                dependencies.AddRange(constructor.GetParameters().Select(p => p.ParameterType));
            }

            // Assert
            foreach (var dependency in dependencies)
            {
                ForbiddenTypes.ShouldNotContain(dependency, $"{type.FullName} depends on {dependency.FullName}");
                ForbiddenTypeNames.ShouldNotContain(dependency.Name, $"{type.FullName} depends on {dependency.FullName}");
            }
        }

        [Theory]
        [MemberData(nameof(PaymentTypes))]
        public void PaymentTypeConstantsShouldNotHoldUrlsOrBucketPaths(string typeName)
        {
            // Arrange
            var type = GetPaymentTypes().Single(t => t.FullName == typeName);

            // Act
            var constants = type.GetFields(ALL_MEMBERS)
                .Where(f => f.IsStatic && f.FieldType == typeof(string) && (f.IsLiteral || f.IsInitOnly))
                .Select(f => (string)f.GetValue(null))
                .Where(v => v != null);

            // Assert
            foreach (var constant in constants)
            {
                foreach (var fragment in ForbiddenConstantFragments)
                {
                    constant.ShouldNotContain(fragment, Case.Insensitive);
                }
            }
        }

        [Fact]
        public void PaymentTypesShouldBeFound()
        {
            var types = GetPaymentTypes().ToList();

            types.ShouldContain(typeof(CheckoutAction));
            types.ShouldContain(typeof(CheckoutExtension));
            types.ShouldContain(typeof(ICheckoutExtension));
        }

        [Fact]
        public void PaymentsShouldResolveThroughTheActionProvider()
        {
            // Arrange
            var container = CreateContainer();

            // Act
            var action = container.GetInstance<IActionProvider>().Get("Payments");

            // Assert
            action.ShouldBeOfType<CheckoutAction>();
            action.Type.ShouldBe("Payments");
        }

        [Fact]
        public void PaymentsShouldBeTheOnlyActionWithItsType()
        {
            // Arrange
            var container = CreateContainer();

            // Act
            var actions = container.GetAllInstances<IAction>().Where(a => a.Type == "Payments").ToList();

            // Assert
            actions.Count.ShouldBe(1);
        }

        [Fact]
        public void PaymentsShouldResolveWhenTheHostDoesNotRegisterTheCheckoutExtension()
        {
            // Arrange
            CheckoutExtension = null;
            var container = CreateContainer();

            // Act
            var action = container.GetInstance<IActionProvider>().Get("Payments");

            // Assert
            action.ShouldBeOfType<CheckoutAction>();
            GetCheckoutExtension(action).ShouldBeOfType<CheckoutExtension>();
        }

        [Fact]
        public async Task FallbackCheckoutExtensionShouldSendThroughTheRegisteredSender()
        {
            // Arrange
            CheckoutExtension = null;
            var container = CreateContainer();
            var extension = container.GetInstance<ICheckoutExtension>();

            // Act
            await extension.CreatePaymentCheckoutAsync(new PaymentCheckoutRequest(), null, CancellationToken);

            // Assert
            await Sender.Received(1).ProcessCommandAsync(
                Arg.Is<Command>(c => c.Uri.ToString() == "/iris/payment/link"), Arg.Any<CancellationToken>());
        }

        [Fact]
        public void BuilderOnlyContainerShouldResolveTheCheckoutExtension()
        {
            // Arrange
            var container = new Container();
            container.Options.EnableAutoVerification = false;
            container.RegisterBuilder();
            container.RegisterInstance(Substitute.For<ISender>());
            container.RegisterInstance(Application);

            // Act
            var extension = container.GetInstance<ICheckoutExtension>();

            // Assert
            extension.ShouldBeOfType<CheckoutExtension>();
            container.GetInstance<ICheckoutExtension>().ShouldBeSameAs(extension);
        }

        [Fact]
        public void PaymentsShouldUseTheCheckoutExtensionTheHostRegistered()
        {
            // Arrange
            var container = CreateContainer();

            // Act
            var action = container.GetInstance<IActionProvider>().Get("Payments");

            // Assert
            GetCheckoutExtension(action).ShouldBeSameAs(CheckoutExtension);
        }

        private static object GetCheckoutExtension(IAction action)
        {
            return typeof(CheckoutAction)
                .GetField("_checkoutExtension", BindingFlags.NonPublic | BindingFlags.Instance)
                .GetValue(action);
        }

        private static IEnumerable<Type> GetPaymentTypes()
        {
            var builderTypes = typeof(CheckoutAction).Assembly.GetTypes()
                .Where(t => t.Namespace != null
                            && t.Namespace.StartsWith(typeof(CheckoutAction).Namespace, StringComparison.Ordinal));
            var clientTypes = typeof(CheckoutExtension).Assembly.GetTypes()
                .Where(t => string.Equals(t.Namespace, typeof(CheckoutExtension).Namespace, StringComparison.Ordinal));

            return builderTypes.Concat(clientTypes)
                .Where(t => !t.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false));
        }
    }
}
