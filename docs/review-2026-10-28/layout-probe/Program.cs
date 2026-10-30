using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KasapPOS.Core;
using KasapPOS.Data;
using KasapPOS.WPF.ViewModels;
using KasapPOS.WPF.Views;

public class LayoutReview
{
 [STAThread]
 public static void Main()
 {
  var root=Path.Combine(AppContext.BaseDirectory,"render-"+Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(root);
  Environment.SetEnvironmentVariable("KASAPPOS_DB_PATH",Path.Combine(root,"layout-test.db"));
  using(var db=new AppDbContext()) DatabaseInitializer.InitializeAsync(db).GetAwaiter().GetResult();
  UserContext.SignIn(new User {Username="layout-audit",FullName="Layout audit",Role=UserRole.Admin});
  var app=new KasapPOS.WPF.App(); app.InitializeComponent();
  foreach(var width in new[]{790,1150})
  {
   var cases=new (string,Func<FrameworkElement>)[] {
    ("sale",()=>new SaleView {DataContext=new SaleViewModel()}),
    ("products",()=>new ProductView {DataContext=new ProductListViewModel()}),
    ("customers",()=>new CustomerView {DataContext=new CustomerListViewModel()}),
    ("cash",()=>new CashRegisterView {DataContext=new CashRegisterViewModel()}),
    ("carcass",()=>new CarcassView {DataContext=new CarcassViewModel()}),
    ("reports",()=>new DashboardView {DataContext=new DashboardViewModel()})
   };
   foreach(var (name,create) in cases)
   {
    try {
     var view=create();
     view.Width=width;view.Height=600;
     view.Measure(new Size(width,600));view.Arrange(new Rect(0,0,width,600));view.UpdateLayout();
     var bitmap=new RenderTargetBitmap(width,600,96,96,PixelFormats.Pbgra32);bitmap.Render(view);
     var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
     var path=Path.Combine(root,$"{name}-{width}x600.png");
     using(var stream=File.Create(path)) encoder.Save(stream);
     Console.WriteLine("RENDER | "+path);
    } catch(Exception ex) {Console.WriteLine("RENDER FAIL | "+name+" | "+ex.Message);}
   }
  }
  Console.WriteLine("RENDER ROOT | "+root);
  app.Shutdown();
 }
}
