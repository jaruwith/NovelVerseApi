using System.Reflection;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ApplicationParts;

namespace NovelVerse.Api.Configuration;

public sealed class DevelopmentOnlyControllerFeatureProvider(bool isDevelopment) : IApplicationFeatureProvider<ControllerFeature>
{
    public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
    {
        if (isDevelopment) return;
        foreach (var controller in feature.Controllers.Where(type => type.GetCustomAttribute<DevelopmentOnlyControllerAttribute>() is not null).ToArray())
            feature.Controllers.Remove(controller);
    }
}
