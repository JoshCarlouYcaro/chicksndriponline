CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" TEXT NOT NULL CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY,
    "ProductVersion" TEXT NOT NULL
);

BEGIN TRANSACTION;

CREATE TABLE "AppSettings" (
    "Key" TEXT NOT NULL CONSTRAINT "PK_AppSettings" PRIMARY KEY,
    "Value" TEXT NULL
);

CREATE TABLE "Categories" (
    "CategoryID" INTEGER NOT NULL CONSTRAINT "PK_Categories" PRIMARY KEY AUTOINCREMENT,
    "CategoryName" TEXT NOT NULL,
    "DisplayOrder" INTEGER NOT NULL,
    "IsActive" INTEGER NOT NULL,
    "IsTest" INTEGER NOT NULL
);

CREATE TABLE "DataProtectionKeys" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_DataProtectionKeys" PRIMARY KEY AUTOINCREMENT,
    "FriendlyName" TEXT NULL,
    "Xml" TEXT NULL
);

CREATE TABLE "DeviceSubscriptions" (
    "DeviceSubscriptionID" INTEGER NOT NULL CONSTRAINT "PK_DeviceSubscriptions" PRIMARY KEY AUTOINCREMENT,
    "Endpoint" TEXT NOT NULL,
    "P256dh" TEXT NOT NULL,
    "Auth" TEXT NOT NULL,
    "UserID" INTEGER NULL,
    "CreatedAt" TEXT NOT NULL
);

CREATE TABLE "Expenses" (
    "ExpenseID" INTEGER NOT NULL CONSTRAINT "PK_Expenses" PRIMARY KEY AUTOINCREMENT,
    "ExpenseDate" TEXT NOT NULL,
    "Category" TEXT NOT NULL,
    "Description" TEXT NULL,
    "Amount" TEXT NOT NULL,
    "IsTest" INTEGER NOT NULL
);

CREATE TABLE "Users" (
    "UserID" INTEGER NOT NULL CONSTRAINT "PK_Users" PRIMARY KEY AUTOINCREMENT,
    "Username" TEXT NOT NULL,
    "PasswordHash" TEXT NOT NULL,
    "Role" TEXT NOT NULL
);

CREATE TABLE "Products" (
    "ProductID" INTEGER NOT NULL CONSTRAINT "PK_Products" PRIMARY KEY AUTOINCREMENT,
    "CategoryID" INTEGER NOT NULL,
    "Name" TEXT NOT NULL,
    "Flavor" TEXT NULL,
    "SellingPrice" TEXT NOT NULL,
    "CostPrice" TEXT NOT NULL,
    "StockQuantity" INTEGER NOT NULL,
    "LowStockThreshold" INTEGER NOT NULL,
    "IsActive" INTEGER NOT NULL,
    "IsTest" INTEGER NOT NULL,
    "IsAvailable" INTEGER NOT NULL,
    "ImagePath" TEXT NULL,
    CONSTRAINT "FK_Products_Categories_CategoryID" FOREIGN KEY ("CategoryID") REFERENCES "Categories" ("CategoryID") ON DELETE RESTRICT
);

CREATE TABLE "Orders" (
    "OrderID" INTEGER NOT NULL CONSTRAINT "PK_Orders" PRIMARY KEY AUTOINCREMENT,
    "OrderNumber" TEXT NOT NULL,
    "OrderDate" TEXT NOT NULL,
    "OrderType" TEXT NOT NULL,
    "DiscountType" TEXT NULL,
    "DiscountAmount" TEXT NOT NULL,
    "DeliveryFee" TEXT NOT NULL,
    "PaymentMethod" TEXT NOT NULL,
    "BankName" TEXT NULL,
    "IsTest" INTEGER NOT NULL,
    "TotalAmount" TEXT NOT NULL,
    "TotalCost" TEXT NOT NULL,
    "CashTendered" TEXT NOT NULL,
    "ChangeAmount" TEXT NOT NULL,
    "CashierID" INTEGER NULL,
    "Status" TEXT NOT NULL,
    "Source" TEXT NOT NULL,
    "FulfillmentStatus" TEXT NULL,
    "CustomerName" TEXT NULL,
    "CustomerPhone" TEXT NULL,
    "DeliveryAddress" TEXT NULL,
    "CustomerNotes" TEXT NULL,
    "PaymentReference" TEXT NULL,
    "PublicToken" TEXT NULL,
    "StatusUpdatedAt" TEXT NULL,
    CONSTRAINT "FK_Orders_Users_CashierID" FOREIGN KEY ("CashierID") REFERENCES "Users" ("UserID") ON DELETE RESTRICT
);

CREATE TABLE "InventoryLogs" (
    "LogID" INTEGER NOT NULL CONSTRAINT "PK_InventoryLogs" PRIMARY KEY AUTOINCREMENT,
    "ProductID" INTEGER NOT NULL,
    "ActionType" TEXT NOT NULL,
    "QuantityChanged" INTEGER NOT NULL,
    "UnitCost" TEXT NOT NULL,
    "DateLogged" TEXT NOT NULL,
    "OrderID" INTEGER NULL,
    CONSTRAINT "FK_InventoryLogs_Products_ProductID" FOREIGN KEY ("ProductID") REFERENCES "Products" ("ProductID") ON DELETE RESTRICT
);

CREATE TABLE "OrderItems" (
    "OrderItemID" INTEGER NOT NULL CONSTRAINT "PK_OrderItems" PRIMARY KEY AUTOINCREMENT,
    "OrderID" INTEGER NOT NULL,
    "ProductID" INTEGER NOT NULL,
    "Quantity" INTEGER NOT NULL,
    "UnitPrice" TEXT NOT NULL,
    "UnitCost" TEXT NOT NULL,
    "Subtotal" TEXT NOT NULL,
    CONSTRAINT "FK_OrderItems_Orders_OrderID" FOREIGN KEY ("OrderID") REFERENCES "Orders" ("OrderID") ON DELETE CASCADE,
    CONSTRAINT "FK_OrderItems_Products_ProductID" FOREIGN KEY ("ProductID") REFERENCES "Products" ("ProductID") ON DELETE RESTRICT
);

CREATE UNIQUE INDEX "IX_DeviceSubscriptions_Endpoint" ON "DeviceSubscriptions" ("Endpoint");

CREATE INDEX "IX_Expenses_ExpenseDate" ON "Expenses" ("ExpenseDate");

CREATE INDEX "IX_InventoryLogs_ProductID" ON "InventoryLogs" ("ProductID");

CREATE INDEX "IX_OrderItems_OrderID" ON "OrderItems" ("OrderID");

CREATE INDEX "IX_OrderItems_ProductID" ON "OrderItems" ("ProductID");

CREATE INDEX "IX_Orders_CashierID" ON "Orders" ("CashierID");

CREATE INDEX "IX_Orders_OrderDate" ON "Orders" ("OrderDate");

CREATE UNIQUE INDEX "IX_Orders_PublicToken" ON "Orders" ("PublicToken");

CREATE INDEX "IX_Orders_Source_Status" ON "Orders" ("Source", "Status");

CREATE INDEX "IX_Products_CategoryID" ON "Products" ("CategoryID");

CREATE UNIQUE INDEX "IX_Users_Username" ON "Users" ("Username");

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261213164818_InitialCreate', '8.0.34');

COMMIT;

