# StockFlow – Inventory and Sales Management System

## CSE 325 Group Project

### Team Members
1. Kevin Cross Minchakpu
2. Enoh Uwem Akpan
3. Essodong Guillaume NGnama


## 1. Project Overview

StockFlow is a web-based inventory and sales management system designed for small retail businesses.

The application provides a centralized platform for managing products, categories, inventory, customers, employees, orders, sales, and payments. It helps businesses monitor stock levels, manage daily operations, track sales activities, and generate business reports.

The system provides separate administrative and employee workspaces with role-based access control.

## 2. Project Objectives

- Develop a functional .NET web application using Blazor.
- Implement secure authentication and authorization.
- Establish Admin and Employee roles.
- Provide product, category, customer, and employee management.
- Track inventory transactions and stock levels.
- Support order creation, confirmation, cancellation, and conversion to sales.
- Automatically deduct inventory when confirmed orders are converted into sales.
- Prevent inventory from becoming negative through stock validation.
- Support sales payments and payment tracking.
- Provide sales voiding and inventory reversal functionality for administrators.
- Monitor low-stock products.
- Generate business and inventory reports.
- Provide a responsive user interface.
- Implement automated tests for important application workflows.

## 3. Technology Stack

| Technology | Purpose |
|---|---|
| C# | Application programming language |
| .NET 10 | Application framework |
| ASP.NET Core | Web application infrastructure |
| Blazor | Interactive web user interface |
| ASP.NET Core Identity | User authentication and account management |
| Entity Framework Core | Database access and ORM |
| PostgreSQL | Relational database |
| Npgsql | PostgreSQL database provider |
| HTML5 | Application structure |
| CSS3 | Custom application styling |
| MSTest | Automated testing |
| Git and GitHub | Version control and collaboration |
| Trello | Project task management |

## 4. Main Features

### Authentication and Authorization
- Secure user sign-in and sign-out.
- Admin and Employee roles.
- Role-based access restrictions.
- Protected application routes.
- Account and authentication management.

### Administration
- Administrative dashboard.
- Product management.
- Category management.
- Inventory management.
- Customer management.
- Employee account management.
- Order management.
- Sales management.
- Payment tracking.
- Business reports.

### Employee Operations
- Employee dashboard.
- Product viewing.
- Inventory viewing.
- Order management.
- Sales operations.
- Access limited by employee authorization policies.

### Inventory Management
- Stock receiving.
- Stock issuing.
- Stock adjustments.
- Stock returns.
- Inventory transaction tracking.
- Low-stock monitoring.
- Stock availability validation.

### Order Management
- Registered customer and walk-in customer orders.
- Order creation and management.
- Order confirmation and cancellation.
- Conversion of confirmed orders into sales.

### Sales and Payments
- Sales records and details.
- Payment recording.
- Payment status tracking.
- Outstanding payment monitoring.
- Administrative sale voiding with a mandatory reason.
- Inventory reversal when a sale is voided.

### Reports
- Revenue summaries.
- Payment and outstanding balance summaries.
- Cost of goods sold and gross profit.
- Inventory valuation.
- Top-selling products.
- Low-stock information.
- Inventory movement summaries.

## 5. User Roles

### Administrator
The Administrator has access to the administrative workspace and authorized management operations, including:
- Managing products and categories.
- Managing inventory.
- Managing customers and employees.
- Managing orders and sales.
- Recording and reviewing payments.
- Voiding sales.
- Accessing business reports.

### Employee
Employees have access to the employee workspace and authorized operational activities, including:
- Viewing products.
- Viewing inventory.
- Managing permitted orders.
- Performing authorized sales operations.

Administrative operations and reports remain restricted to authorized administrators.

## 6. Project Structure

The solution is organized into application and automated testing projects.

- **StockFlow:** Main web application.
- **StockFlow.Tests:** Automated test project.

The main application contains components, layouts, services, data access, models, and configuration files.

Important application areas include:

- `Components/` – Blazor pages, layouts, and reusable UI components.
- `Components/Services/` – Application business logic and services.
- `Data/` – Database context, initialization, and seeding.
- `Models/` – Application entities and related models.
- `StockFlow.Tests/` – Automated tests.

## 7. Prerequisites

Before running StockFlow locally, install:

- .NET 10 SDK.
- PostgreSQL.
- Git.
- A code editor such as Visual Studio or Visual Studio Code.

The Entity Framework Core command-line tools may also be required for database migration operations.

## 8. Local Installation and Setup

### Step 1: Clone the repository

```bash
git clone https://github.com/kminchakpu/stockflow-inventory-management.git
```

### Step 2: Open the project directory

```bash
cd stockflow-inventory-management
```

### Step 3: Restore dependencies

```bash
dotnet restore
```

### Step 4: Configure the database

Create a PostgreSQL database for StockFlow.

Configure the appropriate database connection string using the application's local configuration.

Do not commit passwords, production connection strings, or other sensitive credentials to GitHub.

### Step 5: Apply database migrations

After configuring the database, apply the existing Entity Framework Core migrations using the appropriate project and startup-project paths.

For example, where the web application project is the startup project:

```bash
dotnet ef database update --project StockFlow --startup-project StockFlow
```

### Step 6: Build the application

### Step 6: Application Initialization

During application startup, StockFlow automatically:

1. Applies pending Entity Framework Core database migrations.
2. Creates the Admin and Employee roles if they do not already exist.
3. Provisions the initial administrator account when the required `BootstrapAdmin` configuration values are supplied.

The initial administrator must be configured using .NET User Secrets for local development or an appropriate secure configuration provider for production.

No separate manual role creation is required.

### Step 7: Run the application

```bash
# Run using the HTTP profile
dotnet run --project StockFlow.csproj --launch-profile http

# Run using the HTTPS profile
dotnet run --project StockFlow.csproj --launch-profile https
```
Use the application URL displayed in the terminal to access StockFlow.

**Note:** Local configuration, database setup, and initial administrator account provisioning must be completed before the application can be used.

## 9. Running Automated Tests

The project uses MSTest to test application services, authentication, authorization, and business operations.

Run the complete test suite from the repository root:

```bash
dotnet test .\StockFlow.Tests\StockFlow.Tests.csproj
```

To run the complete solution build:

```bash
dotnet build
```

The test project targets .NET 10 and uses MSTest 3.6.4, Microsoft.NET.Test.Sdk 17.12.0, and Npgsql 10.0.3.

To build the application separately:

```bash
dotnet build .\StockFlow.csproj
```

The test project covers important application behavior, including authentication, authorization, inventory operations, orders, sales, and other business workflows.

Some integration tests require a properly configured PostgreSQL test database.

## 10. Database and Security

### Initial Administrator and Role Provisioning

StockFlow uses two seeders to initialize application roles and provision the initial administrator account.

**IdentitySeeder**

The application creates the following roles if they do not already exist:

- Admin
- Employee

**AdminAccountSeeder**

The initial administrator is provisioned using configuration values:

| Configuration key | Description |
|---|---|
| `BootstrapAdmin:Email` | Administrator email |
| `BootstrapAdmin:Password` | Initial administrator password |
| `BootstrapAdmin:FirstName` | Administrator first name |
| `BootstrapAdmin:LastName` | Administrator last name |
| `BootstrapAdmin:ResetPassword` | Determines whether an existing administrator's password is reset during startup |

All four identity settings must be provided to create the initial administrator. If all four are absent, administrator provisioning is skipped. Partially configured identity settings cause startup provisioning to fail.

If the configured email already belongs to an administrator, no duplicate account is created. An existing account that does not have the Admin role causes provisioning to fail.

For local development, configure these values using .NET User Secrets. Never commit administrator passwords or other sensitive credentials to the repository.

Password resetting should only be enabled intentionally. When enabled, the configured password is applied to an existing administrator account during provisioning.

StockFlow uses PostgreSQL with Entity Framework Core for data persistence.

ASP.NET Core Identity manages user authentication and role membership.

Important security considerations include:

- Enforcing authorization policies on protected pages and services.
- Protecting administrative operations from unauthorized access.
- Using secure authentication cookies.
- Protecting sensitive configuration values.
- Validating business operations before modifying inventory.
- Preserving audit information for administrative sale voiding.

Production secrets must be supplied through an appropriate secure configuration mechanism rather than committed to the repository.

## 11. Team Collaboration

GitHub is used for source-code management, branches, commits, and pull requests.

Trello is used to organize development tasks and monitor project progress.

### Team Collaboration Rules

| Activity | Team Rule |
|---|---|
| Starting work | Pull the latest branch before editing |
| New feature | Create a feature branch |
| Saving changes | Commit changes regularly |
| Commit messages | Describe the actual change |
| Submitting work | Create a Pull Request |
| Code review | Another team member reviews the changes |
| Merging | Merge approved changes into the main branch |
| Final release | Merge tested code into main |

## 12. Example Git Commands

### Get the latest changes

```bash
git pull origin main
```

### Create a feature branch

```bash
git checkout -b feature/products
```

### Stage changes

```bash
git add .
```

### Commit changes

```bash
git commit -m "Add product management functionality"
```

### Push the feature branch

```bash
git push -u origin feature/products
```

## 13. Project Status

StockFlow has progressed beyond its initial authentication implementation. Its core inventory, order, sales, payment, employee management, and reporting functionality has been developed.

The remaining project activities include final technical documentation, production configuration and deployment readiness checks, and final end-to-end testing.

## 14. Future Improvements

Potential future enhancements include:
- Additional reporting and analytics.
- Improved operational dashboards.
- Further deployment and monitoring capabilities.
- Additional automated integration and end-to-end tests.

---
