namespace DataverseProxyGenerator.Tests;

internal static class LocalCustomApiTestSource
{
    public const string Framework = """
        using System;
        namespace XrmPluginCore
        {
            public abstract class Plugin
            {
                protected CustomApis.CustomApiConfigBuilder RegisterAPI(string name, Action<object> action) => throw new Exception("Must not instantiate plug-ins");
                protected CustomApis.CustomApiConfigBuilder RegisterAPI<T>(string name, string handlerMethodName) => throw new Exception();
                protected CustomApis.CustomApiConfigBuilder RegisterAPI<T>(string name, Action<T> action) => throw new Exception();
            }
        }
        namespace XrmPluginCore.Enums
        {
            public enum CustomApiParameterType { Boolean, DateTime, Decimal, Entity, EntityCollection, EntityReference, Float, Integer, Money, Picklist, String, StringArray, Guid }
            public enum BindingType { Global, Entity, EntityCollection }
        }
        namespace XrmPluginCore.CustomApis
        {
            public class CustomApiConfigBuilder
            {
                public CustomApiConfigBuilder AddRequestParameter(string uniqueName, Enums.CustomApiParameterType type, string displayName = null, string description = null, bool isCustomizable = false, bool isOptional = false, string logicalEntityName = null) => this;
                public CustomApiConfigBuilder AddResponseProperty(string uniqueName, Enums.CustomApiParameterType type, string displayName = null, string description = null, bool isCustomizable = false, string logicalEntityName = null) => this;
                public CustomApiConfigBuilder SetDescription(string description) => this;
                public CustomApiConfigBuilder MakeFunction() => this;
                public CustomApiConfigBuilder MakePrivate() => this;
                public CustomApiConfigBuilder Bind<T>(Enums.BindingType bindingType) => this;
            }
        }
        """;

    public static string Plugin(string registration) => """
        using XrmPluginCore;
        using XrmPluginCore.Enums;
        public class TestApi : Plugin
        {
            private const string ApiName = "prefix_Test";
            private const string ParameterName = "Count";
            public TestApi()
            {
        """ + registration + """
            }
            private void Handle(object context) { }
        }
        """;
}