using System.Windows;

namespace WAWP;

public interface IViewFactory
{
    FrameworkElement? ResolveView(object viewModel);
}
