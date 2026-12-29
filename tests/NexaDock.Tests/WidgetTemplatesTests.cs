using System.Windows;

namespace NexaDock.Tests;

/// <summary>A style used before the line that defines it only fails when the card opens, so every template is built here.</summary>
public sealed class WidgetTemplatesTests
{
    [Fact]
    public void EveryTemplateFindsItsResources()
    {
        var failures = new List<string>();
        var built = 0;
        var thread = new Thread(() =>
        {
            try
            {
                _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
                var templates = (ResourceDictionary)Application.LoadComponent(
                    new Uri("/NexaDock.UI;component/Views/WidgetTemplates.xaml", UriKind.Relative));
                foreach (var key in templates.Keys)
                {
                    try
                    {
                        if (templates[key] is DataTemplate template)
                        {
                            template.LoadContent();
                            built++;
                        }
                    }
                    catch (Exception ex)
                    {
                        failures.Add($"{key}: {ex.GetBaseException().Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                failures.Add(ex.ToString());
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Empty(failures);
        Assert.True(built > 20, $"Only {built} templates were built.");
    }
}
