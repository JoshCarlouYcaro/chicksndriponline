using ChicksNDrip.Data;
using ChicksNDrip.Helpers;
using ChicksNDrip.Models;
using ChicksNDrip.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Controllers;

[Authorize(Roles = Const.Admin)]
public class AdminController : Controller
{
    private static readonly string[] AllowedExtensions = { ".jpg", ".jpeg", ".png", ".webp" };
    private const long MaxImageBytes = 5 * 1024 * 1024;

    private readonly AppDbContext _db;
    private readonly IImageStore _images;
    private readonly SettingsService _settings;
    private readonly PushService _push;
    private readonly ILogger<AdminController> _logger;

    public AdminController(AppDbContext db, IImageStore images, SettingsService settings, PushService push, ILogger<AdminController> logger)
    {
        _db = db;
        _images = images;
        _settings = settings;
        _push = push;
        _logger = logger;
    }

    public IActionResult Index()
    {
        return RedirectToAction("Dashboard");
    }

    // ------------------------------------------------------------------ Dashboard
    public IActionResult Dashboard(string range, DateTime? fromDate, DateTime? toDate)
    {
        DateTime today = AppClock.Today, start, end;
        string label;
        switch ((range ?? "today").ToLowerInvariant())
        {
            case "yesterday":
                range = "yesterday"; start = today.AddDays(-1); end = today; label = "Yesterday"; break;
            case "week":
                {
                    range = "week";
                    int diff = ((int)today.DayOfWeek + 6) % 7;
                    start = today.AddDays(-diff); end = start.AddDays(7); label = "This Week"; break;
                }
            case "month":
                range = "month"; start = new DateTime(today.Year, today.Month, 1); end = start.AddMonths(1); label = "This Month"; break;
            case "custom":
                range = "custom";
                start = (fromDate ?? today).Date;
                end = (toDate ?? start).Date.AddDays(1);
                if (end <= start) end = start.AddDays(1);
                label = start.ToString("MMM d, yyyy") + (end.AddDays(-1) > start ? " to " + end.AddDays(-1).ToString("MMM d, yyyy") : "");
                break;
            default:
                range = "today"; start = today; end = today.AddDays(1); label = "Today"; break;
        }

        var todaySummary = Summarize(today, today.AddDays(1), out _);
        var period = Summarize(start, end, out var banks);

        // Aggregated in memory so decimal sums behave the same on PostgreSQL and SQLite.
        var items = _db.OrderItems.AsNoTracking()
            .Where(i => i.Order.Status == Const.Completed && i.Order.OrderDate >= start && i.Order.OrderDate < end)
            .Select(i => new { i.ProductID, i.Quantity, i.Subtotal })
            .ToList();
        var best = items
            .GroupBy(i => i.ProductID)
            .Select(g => new { ProductID = g.Key, Qty = g.Sum(x => x.Quantity), Revenue = g.Sum(x => x.Subtotal) })
            .OrderByDescending(x => x.Qty).ThenByDescending(x => x.Revenue)
            .Take(5)
            .ToList();
        var ids = best.Select(b => b.ProductID).ToList();
        var names = _db.Products.AsNoTracking()
            .Where(p => ids.Contains(p.ProductID))
            .ToList()
            .ToDictionary(p => p.ProductID, p => p.Label);

        var recent = _db.Orders.AsNoTracking()
            .Where(o => o.OrderDate >= start && o.OrderDate < end)
            .OrderByDescending(o => o.OrderDate)
            .Take(25)
            .Select(o => new OrderRow
            {
                OrderID = o.OrderID,
                OrderNumber = o.OrderNumber,
                OrderDate = o.OrderDate,
                OrderType = o.OrderType,
                ItemsSold = o.Items.Sum(i => i.Quantity),
                DeliveryFee = o.DeliveryFee,
                TotalAmount = o.TotalAmount,
                PaymentMethod = o.PaymentMethod,
                BankName = o.BankName,
                IsTest = o.IsTest,
                Source = o.Source,
                FulfillmentStatus = o.FulfillmentStatus,
                Status = o.Status
            })
            .ToList();

        var onlineToday = OnlineStatsFor(today, today.AddDays(1));

        var vm = new DashboardVM
        {
            Range = range,
            RangeLabel = label,
            From = start,
            To = end.AddDays(-1),
            Today = todaySummary,
            OnlineToday = onlineToday,
            Period = period,
            Banks = banks,
            BestSellers = best.Select(b => new BestSellerRow { Name = names[b.ProductID], Quantity = b.Qty, Revenue = b.Revenue }).ToList(),
            Recent = recent,
            TestCategories = _db.Categories.Count(c => c.IsTest),
            TestProducts = _db.Products.Count(p => p.IsTest),
            TestOrders = _db.Orders.Count(o => o.IsTest)
        };
        return View(vm);
    }

    // Product sales exclude delivery fees. Payment columns show what was actually collected (fees included).
    private PeriodSummary Summarize(DateTime start, DateTime end, out List<BankRow> banks)
    {
        var orders = _db.Orders.AsNoTracking()
            .Where(o => o.Status == Const.Completed && o.OrderDate >= start && o.OrderDate < end)
            .Select(o => new { o.TotalAmount, o.TotalCost, o.DeliveryFee, o.PaymentMethod, o.BankName, o.Source })
            .ToList();
        var expenses = _db.Expenses.AsNoTracking()
            .Where(x => x.ExpenseDate >= start && x.ExpenseDate < end)
            .Select(x => x.Amount)
            .ToList();

        var cash = orders.Where(o => o.PaymentMethod == Const.PayCash).ToList();
        var gcash = orders.Where(o => o.PaymentMethod == Const.PayGCash).ToList();
        var bank = orders.Where(o => o.PaymentMethod == Const.PayBank).ToList();

        banks = bank
            .GroupBy(o => string.IsNullOrWhiteSpace(o.BankName) ? "UNSPECIFIED" : o.BankName.Trim().ToUpperInvariant())
            .Select(g => new BankRow { Name = g.Key, Count = g.Count(), Amount = g.Sum(o => o.TotalAmount) })
            .OrderByDescending(b => b.Amount)
            .ToList();

        return new PeriodSummary
        {
            Orders = orders.Count,
            Sales = orders.Sum(o => o.TotalAmount - o.DeliveryFee),
            Cogs = orders.Sum(o => o.TotalCost),
            Delivery = orders.Sum(o => o.DeliveryFee),
            Expenses = expenses.Sum(),
            Cash = cash.Sum(o => o.TotalAmount), CashCount = cash.Count,
            GCash = gcash.Sum(o => o.TotalAmount), GCashCount = gcash.Count,
            Bank = bank.Sum(o => o.TotalAmount), BankCount = bank.Count,
            OnlineOrders = orders.Count(o => o.Source == Const.SourceOnline),
            OnlineSales = orders.Where(o => o.Source == Const.SourceOnline).Sum(o => o.TotalAmount - o.DeliveryFee)
        };
    }

    // Online order counts by step for one day, plus everything still in progress regardless of the day.
    private OnlineStats OnlineStatsFor(DateTime start, DateTime end)
    {
        var rows = _db.Orders.AsNoTracking()
            .Where(o => o.Source == Const.SourceOnline && o.OrderDate >= start && o.OrderDate < end)
            .Select(o => new { o.FulfillmentStatus, o.Status })
            .ToList();

        return new OnlineStats
        {
            Waiting = rows.Count(r => r.Status == Const.Pending && r.FulfillmentStatus == Const.StepWaiting),
            Preparing = rows.Count(r => r.Status == Const.Pending && r.FulfillmentStatus == Const.StepPreparing),
            OnTheWay = rows.Count(r => r.Status == Const.Pending && r.FulfillmentStatus == Const.StepOnTheWay),
            Delivered = rows.Count(r => r.Status == Const.Completed),
            Cancelled = rows.Count(r => r.Status == Const.Cancelled),
            ActiveNow = _db.Orders.Count(o => o.Source == Const.SourceOnline && o.Status == Const.Pending)
        };
    }

    [HttpPost]
    public IActionResult VoidOrder(int id, string returnUrl)
    {
        using var tx = _db.Database.BeginTransaction();
        var order = _db.Orders.Include(o => o.Items).FirstOrDefault(o => o.OrderID == id);
        if (order == null || order.Status != Const.Completed)
        {
            TempData["Error"] = "That order cannot be voided.";
        }
        else
        {
            var now = AppClock.Now;
            order.Status = Const.Voided;
            foreach (var item in order.Items)
            {
                int qty = item.Quantity;
                int productId = item.ProductID;
                _db.Products.Where(p => p.ProductID == productId)
                    .ExecuteUpdate(s => s.SetProperty(p => p.StockQuantity, p => p.StockQuantity + qty));
                _db.InventoryLogs.Add(new InventoryLog
                {
                    ProductID = productId,
                    ActionType = Const.VoidReturn,
                    QuantityChanged = qty,
                    UnitCost = item.UnitCost,
                    DateLogged = now,
                    OrderID = order.OrderID
                });
            }
            _db.SaveChanges();
            tx.Commit();
            TempData["Success"] = "Order " + order.OrderNumber + " was voided and its items returned to stock.";
        }

        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return Redirect(returnUrl);
        return RedirectToAction("Dashboard");
    }

    // ------------------------------------------------------------------ Categories
    public IActionResult Categories()
    {
        return View(_db.Categories.AsNoTracking().Include(c => c.Products)
            .OrderBy(c => c.DisplayOrder).ThenBy(c => c.CategoryName).ToList());
    }

    [HttpPost]
    public IActionResult SaveCategory([Bind("CategoryID,CategoryName,DisplayOrder,IsActive,IsTest")] Category model)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors)
                .Select(e => e.ErrorMessage).Where(m => !string.IsNullOrEmpty(m)));
            return RedirectToAction("Categories");
        }

        var name = model.CategoryName.Trim();
        var lowered = name.ToLower();
        if (_db.Categories.Any(c => c.CategoryName.ToLower() == lowered && c.CategoryID != model.CategoryID))
        {
            TempData["Error"] = "A category named \"" + name + "\" already exists.";
            return RedirectToAction("Categories");
        }

        if (model.CategoryID == 0)
        {
            _db.Categories.Add(new Category { CategoryName = name, DisplayOrder = model.DisplayOrder, IsActive = model.IsActive, IsTest = model.IsTest });
        }
        else
        {
            var c = _db.Categories.Find(model.CategoryID);
            if (c == null) return NotFound();
            c.CategoryName = name;
            c.DisplayOrder = model.DisplayOrder;
            c.IsActive = model.IsActive;
            c.IsTest = model.IsTest;
        }
        _db.SaveChanges();
        TempData["Success"] = "Category \"" + name + "\" saved.";
        return RedirectToAction("Categories");
    }

    [HttpPost]
    public IActionResult DeleteCategory(int id)
    {
        var c = _db.Categories.Find(id);
        if (c == null) return NotFound();
        if (_db.Products.Any(p => p.CategoryID == id))
        {
            TempData["Error"] = "This category still has products. Move or delete them first, or set the category to inactive.";
        }
        else
        {
            _db.Categories.Remove(c);
            _db.SaveChanges();
            TempData["Success"] = "Category deleted.";
        }
        return RedirectToAction("Categories");
    }

    // ------------------------------------------------------------------ Products
    public IActionResult Products(string q, int? categoryId)
    {
        var query = _db.Products.AsNoTracking().Include(p => p.Category).AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(p => p.Name.ToLower().Contains(term) || (p.Flavor != null && p.Flavor.ToLower().Contains(term)));
        }
        if (categoryId.HasValue) query = query.Where(p => p.CategoryID == categoryId.Value);

        ViewBag.Q = q;
        ViewBag.CategoryId = categoryId;
        ViewBag.Categories = _db.Categories.AsNoTracking().OrderBy(c => c.DisplayOrder).ThenBy(c => c.CategoryName).ToList();
        return View(query.OrderBy(p => p.Category.DisplayOrder).ThenBy(p => p.Name).ThenBy(p => p.Flavor).ToList());
    }

    [HttpGet]
    public IActionResult ProductForm(int? id)
    {
        var vm = new ProductFormVM { IsActive = true, IsAvailable = true, LowStockThreshold = 5 };
        if (id.HasValue)
        {
            var p = _db.Products.AsNoTracking().FirstOrDefault(x => x.ProductID == id.Value);
            if (p == null) return NotFound();
            vm.ProductID = p.ProductID;
            vm.CategoryID = p.CategoryID;
            vm.Name = p.Name;
            vm.Flavor = p.Flavor;
            vm.SellingPrice = p.SellingPrice;
            vm.CostPrice = p.CostPrice;
            vm.StockQuantity = p.StockQuantity;
            vm.LowStockThreshold = p.LowStockThreshold;
            vm.IsActive = p.IsActive;
            vm.IsTest = p.IsTest;
            vm.IsAvailable = p.IsAvailable;
            vm.ExistingImagePath = p.ImagePath;
        }
        vm.Categories = LoadCategories();
        return View(vm);
    }

    [HttpPost]
    public IActionResult ProductForm(ProductFormVM vm)
    {
        // The image is strictly optional: it is only processed when a file was actually chosen.
        bool hasFile = vm.ImageFile != null && vm.ImageFile.Length > 0;
        string ext = null;
        if (hasFile)
        {
            ext = Path.GetExtension(vm.ImageFile.FileName ?? "").ToLowerInvariant();
            if (!AllowedExtensions.Contains(ext) || !(vm.ImageFile.ContentType ?? "").StartsWith("image/"))
                ModelState.AddModelError("ImageFile", "Use a .jpg, .jpeg, .png or .webp image.");
            else if (vm.ImageFile.Length > MaxImageBytes)
                ModelState.AddModelError("ImageFile", "The image must be 5 MB or smaller.");
            else if (!ImageSignature.LooksLikeImage(vm.ImageFile, ext))
                ModelState.AddModelError("ImageFile", "That file is not a valid image.");
        }

        bool isNew = vm.ProductID == 0;
        Product p = null;
        if (!isNew)
        {
            p = _db.Products.Find(vm.ProductID);
            if (p == null) return NotFound();
        }

        if (vm.CategoryID.HasValue && !_db.Categories.Any(c => c.CategoryID == vm.CategoryID.Value))
            ModelState.AddModelError("CategoryID", "That category no longer exists.");

        if (!ModelState.IsValid)
        {
            vm.Categories = LoadCategories();
            if (p != null)
            {
                vm.ExistingImagePath = p.ImagePath;
                vm.StockQuantity = p.StockQuantity;
            }
            return View(vm);
        }

        string oldImage = null;
        if (isNew)
        {
            p = new Product { StockQuantity = vm.StockQuantity };
            _db.Products.Add(p);
        }
        else
        {
            oldImage = p.ImagePath;
        }

        p.CategoryID = vm.CategoryID.Value;
        p.Name = vm.Name.Trim();
        p.Flavor = string.IsNullOrWhiteSpace(vm.Flavor) ? null : vm.Flavor.Trim();
        p.SellingPrice = vm.SellingPrice.Value;
        p.CostPrice = vm.CostPrice.Value;
        p.LowStockThreshold = vm.LowStockThreshold;
        p.IsActive = vm.IsActive;
        p.IsTest = vm.IsTest;
        p.IsAvailable = vm.IsAvailable;

        if (hasFile)
        {
            try
            {
                p.ImagePath = SaveImage(vm.ImageFile, ext);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Product image upload failed.");
                ModelState.AddModelError("ImageFile", "The image could not be uploaded. " + ex.Message);
                vm.Categories = LoadCategories();
                if (!isNew)
                {
                    vm.ExistingImagePath = oldImage;
                    vm.StockQuantity = p.StockQuantity;
                }
                return View(vm);
            }
        }
        else if (vm.RemoveImage)
        {
            p.ImagePath = null;
        }

        _db.SaveChanges();

        if (isNew && p.StockQuantity > 0)
        {
            _db.InventoryLogs.Add(new InventoryLog
            {
                ProductID = p.ProductID,
                ActionType = Const.StockIn,
                QuantityChanged = p.StockQuantity,
                UnitCost = p.CostPrice,
                DateLogged = AppClock.Now
            });
            _db.SaveChanges();
        }

        if ((hasFile || vm.RemoveImage) && !string.IsNullOrEmpty(oldImage)) DeleteImage(oldImage);

        TempData["Success"] = "Product \"" + p.Label + "\" saved.";
        return RedirectToAction("Products");
    }

    [HttpPost]
    public IActionResult DeleteProduct(int id)
    {
        var p = _db.Products.Find(id);
        if (p == null) return NotFound();

        if (_db.OrderItems.Any(i => i.ProductID == id))
        {
            p.IsActive = false;
            _db.SaveChanges();
            TempData["Success"] = "\"" + p.Label + "\" has sales history, so it was hidden from the POS instead of deleted.";
        }
        else
        {
            var image = p.ImagePath;
            _db.InventoryLogs.RemoveRange(_db.InventoryLogs.Where(l => l.ProductID == id));
            _db.Products.Remove(p);
            _db.SaveChanges();
            if (!string.IsNullOrEmpty(image)) DeleteImage(image);
            TempData["Success"] = "Product deleted.";
        }
        return RedirectToAction("Products");
    }

    // ------------------------------------------------------------------ Inventory
    public IActionResult Inventory()
    {
        ViewBag.Logs = _db.InventoryLogs.AsNoTracking().Include(l => l.Product)
            .OrderByDescending(l => l.DateLogged).Take(15).ToList();
        return View(_db.Products.AsNoTracking().Include(p => p.Category)
            .OrderBy(p => p.Name).ThenBy(p => p.Flavor).ToList());
    }

    [HttpPost]
    public IActionResult Restock(int productId, int quantity, decimal unitCost, bool updateCost = false)
    {
        if (quantity < 1 || unitCost < 0)
        {
            TempData["Error"] = "Enter a quantity of at least 1 and a unit cost of zero or more.";
            return RedirectToAction("Inventory");
        }

        var p = _db.Products.AsNoTracking().FirstOrDefault(x => x.ProductID == productId);
        if (p == null) return NotFound();

        using var tx = _db.Database.BeginTransaction();
        _db.Products.Where(x => x.ProductID == productId)
            .ExecuteUpdate(s => s.SetProperty(x => x.StockQuantity, x => x.StockQuantity + quantity));
        if (updateCost)
        {
            _db.Products.Where(x => x.ProductID == productId)
                .ExecuteUpdate(s => s.SetProperty(x => x.CostPrice, x => unitCost));
        }
        _db.InventoryLogs.Add(new InventoryLog
        {
            ProductID = productId,
            ActionType = Const.StockIn,
            QuantityChanged = quantity,
            UnitCost = unitCost,
            DateLogged = AppClock.Now
        });
        _db.SaveChanges();
        tx.Commit();

        TempData["Success"] = "Added " + quantity + " to " + p.Label + ".";
        return RedirectToAction("Inventory");
    }

    // ------------------------------------------------------------------ Expenses
    public IActionResult Expenses(DateTime? fromDate, DateTime? toDate)
    {
        var today = AppClock.Today;
        var f = (fromDate ?? new DateTime(today.Year, today.Month, 1)).Date;
        var t = (toDate ?? today).Date;
        if (t < f) t = f;
        var end = t.AddDays(1);

        var list = _db.Expenses.AsNoTracking()
            .Where(e => e.ExpenseDate >= f && e.ExpenseDate < end)
            .OrderByDescending(e => e.ExpenseDate).ThenByDescending(e => e.ExpenseID)
            .ToList();
        ViewBag.From = f;
        ViewBag.To = t;
        ViewBag.Total = list.Sum(e => e.Amount);
        return View(list);
    }

    [HttpPost]
    public IActionResult AddExpense(DateTime expenseDate, string category, string description, decimal amount, bool isTest = false)
    {
        if (amount <= 0 || string.IsNullOrWhiteSpace(category) || !Const.ExpenseCategories.Contains(category))
        {
            TempData["Error"] = "Choose an expense category and enter an amount greater than zero.";
            return RedirectToAction("Expenses");
        }
        _db.Expenses.Add(new Expense
        {
            ExpenseDate = DateTime.SpecifyKind(expenseDate.Date, DateTimeKind.Unspecified),
            Category = category,
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            Amount = amount,
            IsTest = isTest
        });
        _db.SaveChanges();
        TempData["Success"] = "Expense logged.";
        return RedirectToAction("Expenses");
    }

    [HttpPost]
    public IActionResult DeleteExpense(int id)
    {
        var e = _db.Expenses.Find(id);
        if (e != null)
        {
            _db.Expenses.Remove(e);
            _db.SaveChanges();
            TempData["Success"] = "Expense removed.";
        }
        return RedirectToAction("Expenses");
    }

    // ------------------------------------------------------------------ Test data
    public IActionResult TestData()
    {
        return View(new TestDataVM
        {
            Categories = _db.Categories.Count(c => c.IsTest),
            Products = _db.Products.Count(p => p.IsTest),
            Orders = _db.Orders.Count(o => o.IsTest),
            Expenses = _db.Expenses.Count(e => e.IsTest),
            AllCategories = _db.Categories.Count(),
            AllProducts = _db.Products.Count(),
            AllOrders = _db.Orders.Count(),
            AllExpenses = _db.Expenses.Count()
        });
    }

    [HttpPost]
    public IActionResult LoadSampleData()
    {
        if (_db.Categories.Any(c => c.IsTest))
        {
            TempData["Error"] = "Sample test data is already loaded. Clear it first to load it again.";
            return RedirectToAction("TestData");
        }

        var name = "Test - Chicken";
        if (_db.Categories.Any(c => c.CategoryName.ToLower() == name.ToLower())) name = "Test - Chicken (sample)";

        var category = new Category { CategoryName = name, DisplayOrder = 1, IsActive = true, IsTest = true };
        var samples = new[]
        {
            new { Name = "Test Chicken Meal", Flavor = "Honey Butter", Price = 149m, Cost = 70m, Stock = 50 },
            new { Name = "Test Chicken Meal", Flavor = "Soy Garlic", Price = 149m, Cost = 70m, Stock = 50 },
            new { Name = "Test Boneless Meal", Flavor = "Spicy Buffalo", Price = 159m, Cost = 75m, Stock = 40 },
            new { Name = "Test Unli-Rice", Flavor = (string)null, Price = 39m, Cost = 12m, Stock = 100 }
        };

        using var tx = _db.Database.BeginTransaction();
        _db.Categories.Add(category);
        var created = new List<Product>();
        foreach (var x in samples)
        {
            var product = new Product
            {
                Category = category,
                Name = x.Name,
                Flavor = x.Flavor,
                SellingPrice = x.Price,
                CostPrice = x.Cost,
                StockQuantity = x.Stock,
                LowStockThreshold = 5,
                IsActive = true,
                IsTest = true
            };
            created.Add(product);
            _db.Products.Add(product);
        }
        _db.SaveChanges();

        var now = AppClock.Now;
        foreach (var product in created)
        {
            _db.InventoryLogs.Add(new InventoryLog
            {
                ProductID = product.ProductID,
                ActionType = Const.StockIn,
                QuantityChanged = product.StockQuantity,
                UnitCost = product.CostPrice,
                DateLogged = now
            });
        }
        _db.SaveChanges();
        tx.Commit();

        TempData["Success"] = "Sample test data loaded: 1 category and " + created.Count + " products. Open the POS to try them.";
        return RedirectToAction("TestData");
    }

    // Removes everything marked as test, plus any order that contains a test product. Real data is left alone.
    [HttpPost]
    public IActionResult ClearTestData()
    {
        using var tx = _db.Database.BeginTransaction();

        var testProductIds = _db.Products.Where(p => p.IsTest).Select(p => p.ProductID).ToList();
        var testOrderIds = _db.Orders
            .Where(o => o.IsTest || o.Items.Any(i => testProductIds.Contains(i.ProductID)))
            .Select(o => o.OrderID)
            .ToList();

        // Completed test orders that also sold real products: put that real stock back.
        var restock = _db.OrderItems.AsNoTracking()
            .Where(i => testOrderIds.Contains(i.OrderID) && i.Order.Status == Const.Completed && !testProductIds.Contains(i.ProductID))
            .Select(i => new { i.ProductID, i.Quantity })
            .ToList()
            .GroupBy(i => i.ProductID)
            .Select(g => new { ProductID = g.Key, Qty = g.Sum(x => x.Quantity) })
            .ToList();
        foreach (var r in restock)
        {
            int productId = r.ProductID;
            int qty = r.Qty;
            _db.Products.Where(p => p.ProductID == productId)
                .ExecuteUpdate(s => s.SetProperty(p => p.StockQuantity, p => p.StockQuantity + qty));
        }

        var images = _db.Products.Where(p => p.IsTest && p.ImagePath != null).Select(p => p.ImagePath).ToList();

        _db.InventoryLogs.Where(l => (l.OrderID != null && testOrderIds.Contains(l.OrderID.Value)) || testProductIds.Contains(l.ProductID)).ExecuteDelete();
        _db.OrderItems.Where(i => testOrderIds.Contains(i.OrderID)).ExecuteDelete();
        int orders = _db.Orders.Where(o => testOrderIds.Contains(o.OrderID)).ExecuteDelete();
        int products = _db.Products.Where(p => p.IsTest).ExecuteDelete();
        int categories = _db.Categories.Where(c => c.IsTest && !c.Products.Any()).ExecuteDelete();
        int expenses = _db.Expenses.Where(e => e.IsTest).ExecuteDelete();
        tx.Commit();

        foreach (var image in images) DeleteImage(image);

        TempData["Success"] = "Test data cleared: " + categories + " categories, " + products + " products, " + orders + " orders, " + expenses + " expenses.";
        return RedirectToAction("TestData");
    }

    // Empties the menu, orders, stock history and expenses. Login accounts are kept.
    [HttpPost]
    public IActionResult WipeAllData(string confirm)
    {
        if (confirm != "RESET")
        {
            TempData["Error"] = "Type RESET exactly to wipe all data. Nothing was deleted.";
            return RedirectToAction("TestData");
        }

        using var tx = _db.Database.BeginTransaction();
        var images = _db.Products.Where(p => p.ImagePath != null).Select(p => p.ImagePath).ToList();
        _db.InventoryLogs.ExecuteDelete();
        _db.OrderItems.ExecuteDelete();
        _db.Orders.ExecuteDelete();
        _db.Expenses.ExecuteDelete();
        _db.Products.ExecuteDelete();
        _db.Categories.ExecuteDelete();
        tx.Commit();

        foreach (var image in images) DeleteImage(image);

        TempData["Success"] = "All menu, order, inventory and expense data was wiped. The system is blank again.";
        return RedirectToAction("TestData");
    }

    // ------------------------------------------------------------------ Availability
    [HttpPost]
    public IActionResult ToggleAvailability(int id, string returnUrl)
    {
        var p = _db.Products.Find(id);
        if (p == null) return NotFound();
        p.IsAvailable = !p.IsAvailable;
        _db.SaveChanges();
        TempData["Success"] = "\"" + p.Label + "\" is now " + (p.IsAvailable ? "available." : "marked Not available.");
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return Redirect(returnUrl);
        return RedirectToAction("Products");
    }

    // ------------------------------------------------------------------ Settings
    [HttpGet]
    public IActionResult Settings()
    {
        return View(BuildSettings());
    }

    [HttpPost]
    public IActionResult Settings(SettingsVM vm)
    {
        if (vm.DeliveryFee < 0 || vm.DeliveryFee > 10000)
        {
            TempData["Error"] = "The delivery fee must be between 0 and 10,000.";
            return RedirectToAction("Settings");
        }
        _settings.Set(Const.KeyOnlineEnabled, vm.OnlineEnabled ? "true" : "false");
        _settings.Set(Const.KeyDeliveryFee, Math.Round(vm.DeliveryFee, 2).ToString(System.Globalization.CultureInfo.InvariantCulture));
        _settings.Set(Const.KeyGCashNumber, (vm.GCashNumber ?? "").Trim());
        _settings.Set(Const.KeyGCashName, (vm.GCashName ?? "").Trim());
        TempData["Success"] = "Settings saved.";
        return RedirectToAction("Settings");
    }

    [HttpPost]
    public async Task<IActionResult> TestPush()
    {
        var (sent, failed) = await _push.SendAsync("Test alert", "If you can read this, order alerts work on this device.", "/Pos?tab=online");
        if (sent == 0 && failed == 0)
            TempData["Error"] = "No device has turned on alerts yet. Open the POS on the phone or tablet and tap the bell icon.";
        else
            TempData["Success"] = "Test alert sent to " + sent + " device(s)" + (failed > 0 ? ", " + failed + " failed." : ".");
        return RedirectToAction("Settings");
    }

    private SettingsVM BuildSettings()
    {
        return new SettingsVM
        {
            OnlineEnabled = _settings.OnlineEnabled,
            DeliveryFee = _settings.DeliveryFee,
            GCashNumber = _settings.GCashNumber,
            GCashName = _settings.GCashName,
            CustomerUrl = Request.Scheme + "://" + Request.Host + "/Order",
            PushDevices = _db.DeviceSubscriptions.Count(),
            StorageMode = _images is SupabaseImageStore ? "Supabase Storage" : "Local disk"
        };
    }

    // ------------------------------------------------------------------ Helpers
    private List<SelectListItem> LoadCategories()
    {
        return _db.Categories.AsNoTracking()
            .OrderBy(c => c.DisplayOrder).ThenBy(c => c.CategoryName)
            .ToList()
            .Select(c => new SelectListItem
            {
                Value = c.CategoryID.ToString(),
                Text = c.CategoryName + (c.IsActive ? "" : " (inactive)")
            })
            .ToList();
    }

    private string SaveImage(IFormFile file, string extension)
    {
        return _images.Save(file, extension);
    }

    private void DeleteImage(string path)
    {
        try
        {
            _images.Delete(path);
        }
        catch (Exception)
        {
            // A leftover file is harmless; never fail a save because of cleanup.
        }
    }
}
