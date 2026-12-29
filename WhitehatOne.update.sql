-- WhitehatOne: adds what is new to a database that is already in use.
-- It never deletes data and can be run more than once. It changes only former default names and groups,
-- and moves the assets entered on employee pages into the Asset Inventory.
-- WhitehatOne.complete.sql already contains all of this; it is only for a full reset.
-- Back up the database, select it, and run this whole file.

-- ===== Leave & Holidays =====
CREATE TABLE IF NOT EXISTS hr_leave_rules (
 Id INT AUTO_INCREMENT PRIMARY KEY, Company VARCHAR(100) NOT NULL, Name VARCHAR(100) NOT NULL, Paid BOOLEAN NOT NULL,
 DaysPerYear DECIMAL(6,1) NOT NULL, CarryForward DECIMAL(6,1) NOT NULL, MaxDays DECIMAL(6,1) NULL, HalfDay BOOLEAN NOT NULL,
 Prorate BOOLEAN NOT NULL, Description VARCHAR(500) NULL, Active BOOLEAN NOT NULL, FromYear INT NOT NULL,
 UNIQUE KEY uq_leave_rule(Company,Name)
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_leave_requests (
 Id INT AUTO_INCREMENT PRIMARY KEY, EmployeeId INT NOT NULL, PolicyId INT NOT NULL, StartDate DATE NOT NULL, EndDate DATE NOT NULL,
 HalfDay BOOLEAN NOT NULL, Days DECIMAL(6,1) NOT NULL, Reason VARCHAR(500) NOT NULL, Status VARCHAR(20) NOT NULL,
 SubmittedBy VARCHAR(255) NOT NULL, SubmittedUtc DATETIME(6) NOT NULL, DecidedBy VARCHAR(255) NULL, DecidedUtc DATETIME(6) NULL,
 INDEX ix_leave_request(EmployeeId,StartDate), INDEX ix_leave_status(Status),
 FOREIGN KEY(EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT, FOREIGN KEY(PolicyId) REFERENCES hr_leave_rules(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_leave_adjustments (
 Id INT AUTO_INCREMENT PRIMARY KEY, EmployeeId INT NOT NULL, PolicyId INT NOT NULL, Year INT NOT NULL, Days DECIMAL(6,1) NOT NULL,
 Reason VARCHAR(300) NOT NULL, Actor VARCHAR(255) NOT NULL, AtUtc DATETIME(6) NOT NULL,
 FOREIGN KEY(EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT, FOREIGN KEY(PolicyId) REFERENCES hr_leave_rules(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_holiday_calendar (
 Id INT AUTO_INCREMENT PRIMARY KEY, Company VARCHAR(100) NOT NULL, Name VARCHAR(120) NOT NULL, Kind VARCHAR(20) NOT NULL,
 Day DATE NULL, Weekday INT NULL, INDEX ix_holiday(Company,Day)
) ENGINE=InnoDB;
-- Payroll: salary rules per company, salaries, advances, one-time amounts, monthly payrolls and payslips
CREATE TABLE IF NOT EXISTS hr_salary_rules (
 Id INT AUTO_INCREMENT PRIMARY KEY, Company VARCHAR(100) NOT NULL UNIQUE, BasicPercent DECIMAL(5,2) NOT NULL, HraPercent DECIMAL(5,2) NOT NULL,
 PfPercent DECIMAL(5,2) NOT NULL, PfCeiling DECIMAL(12,2) NULL, EsiPercent DECIMAL(5,2) NOT NULL, EsiLimit DECIMAL(12,2) NULL,
 ProfessionalTax DECIMAL(12,2) NOT NULL, DeductAbsence BOOLEAN NOT NULL
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_salary_rates (
 Id INT AUTO_INCREMENT PRIMARY KEY, EmployeeId INT NOT NULL, FromMonth DATE NOT NULL, Monthly DECIMAL(12,2) NOT NULL,
 IncomeTax DECIMAL(12,2) NOT NULL, Note VARCHAR(300) NULL, UNIQUE KEY uq_salary_rate(EmployeeId,FromMonth),
 FOREIGN KEY(EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_salary_adjustments (
 Id INT AUTO_INCREMENT PRIMARY KEY, EmployeeId INT NOT NULL, Month DATE NOT NULL, Kind VARCHAR(30) NOT NULL, Amount DECIMAL(12,2) NOT NULL,
 Reason VARCHAR(300) NOT NULL, Actor VARCHAR(255) NOT NULL, AtUtc DATETIME(6) NOT NULL, INDEX ix_salary_adjustment(Month,EmployeeId),
 FOREIGN KEY(EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_salary_advances (
 Id INT AUTO_INCREMENT PRIMARY KEY, EmployeeId INT NOT NULL, GivenOn DATE NOT NULL, Amount DECIMAL(12,2) NOT NULL, Instalment DECIMAL(12,2) NOT NULL,
 FromMonth DATE NOT NULL, Reason VARCHAR(300) NOT NULL, Actor VARCHAR(255) NOT NULL, AtUtc DATETIME(6) NOT NULL,
 FOREIGN KEY(EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_salary_runs (
 Id INT AUTO_INCREMENT PRIMARY KEY, Company VARCHAR(100) NOT NULL, Month DATE NOT NULL, Status VARCHAR(20) NOT NULL,
 Actor VARCHAR(255) NOT NULL, AtUtc DATETIME(6) NOT NULL, UNIQUE KEY uq_salary_run(Company,Month)
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_payslips (
 Id INT AUTO_INCREMENT PRIMARY KEY, RunId INT NOT NULL, EmployeeId INT NOT NULL, Month DATE NOT NULL, Name VARCHAR(100) NOT NULL,
 Department VARCHAR(100) NOT NULL, Designation VARCHAR(100) NOT NULL, MonthDays INT NOT NULL, UnpaidDays DECIMAL(6,1) NOT NULL,
 UnpaidManual DECIMAL(6,1) NULL, Monthly DECIMAL(12,2) NOT NULL, Basic DECIMAL(12,2) NOT NULL, Hra DECIMAL(12,2) NOT NULL,
 Special DECIMAL(12,2) NOT NULL, Reimbursed DECIMAL(12,2) NOT NULL, Bonus DECIMAL(12,2) NOT NULL, Pf DECIMAL(12,2) NOT NULL,
 Esi DECIMAL(12,2) NOT NULL, ProfessionalTax DECIMAL(12,2) NOT NULL, IncomeTax DECIMAL(12,2) NOT NULL, Other DECIMAL(12,2) NOT NULL,
 Advance DECIMAL(12,2) NOT NULL, Net DECIMAL(12,2) NOT NULL, UNIQUE KEY uq_payslip(EmployeeId,Month),
 FOREIGN KEY(RunId) REFERENCES hr_salary_runs(Id) ON DELETE RESTRICT, FOREIGN KEY(EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_salary_recoveries (
 Id INT AUTO_INCREMENT PRIMARY KEY, AdvanceId INT NOT NULL, PayslipId INT NOT NULL, Amount DECIMAL(12,2) NOT NULL,
 FOREIGN KEY(AdvanceId) REFERENCES hr_salary_advances(Id) ON DELETE RESTRICT, FOREIGN KEY(PayslipId) REFERENCES hr_payslips(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
-- ===== Branches: address, and active or inactive =====
-- Each column is added only when it is missing. Existing branches stay active.
SET @change=IF((SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='hr_offices' AND COLUMN_NAME='Address')=0,
 'ALTER TABLE hr_offices ADD COLUMN Address VARCHAR(300) NULL','DO 0');
PREPARE change_branch FROM @change; EXECUTE change_branch; DEALLOCATE PREPARE change_branch;
SET @change=IF((SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='hr_offices' AND COLUMN_NAME='City')=0,
 'ALTER TABLE hr_offices ADD COLUMN City VARCHAR(100) NULL','DO 0');
PREPARE change_branch FROM @change; EXECUTE change_branch; DEALLOCATE PREPARE change_branch;
SET @change=IF((SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='hr_offices' AND COLUMN_NAME='State')=0,
 'ALTER TABLE hr_offices ADD COLUMN State VARCHAR(100) NULL','DO 0');
PREPARE change_branch FROM @change; EXECUTE change_branch; DEALLOCATE PREPARE change_branch;
SET @change=IF((SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='hr_offices' AND COLUMN_NAME='PostalCode')=0,
 'ALTER TABLE hr_offices ADD COLUMN PostalCode VARCHAR(12) NULL','DO 0');
PREPARE change_branch FROM @change; EXECUTE change_branch; DEALLOCATE PREPARE change_branch;
SET @change=IF((SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='hr_offices' AND COLUMN_NAME='Active')=0,
 'ALTER TABLE hr_offices ADD COLUMN Active BOOLEAN NOT NULL DEFAULT 1','DO 0');
PREPARE change_branch FROM @change; EXECUTE change_branch; DEALLOCATE PREPARE change_branch;
-- ===== Shifts: the time in which employees may clock in =====
-- Until these two times are entered, a shift accepts clock-in from its start until 30 minutes later.
SET @change=IF((SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='hr_shifts' AND COLUMN_NAME='ClockInFrom')=0,
 'ALTER TABLE hr_shifts ADD COLUMN ClockInFrom TIME NULL','DO 0');
PREPARE change_shift FROM @change; EXECUTE change_shift; DEALLOCATE PREPARE change_shift;
SET @change=IF((SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='hr_shifts' AND COLUMN_NAME='ClockInUntil')=0,
 'ALTER TABLE hr_shifts ADD COLUMN ClockInUntil TIME NULL','DO 0');
PREPARE change_shift FROM @change; EXECUTE change_shift; DEALLOCATE PREPARE change_shift;
-- ===== Clock-in and clock-out that need HR approval =====
CREATE TABLE IF NOT EXISTS hr_punch_reviews (
 Id INT AUTO_INCREMENT PRIMARY KEY, PunchId INT NOT NULL UNIQUE, Reason VARCHAR(300) NOT NULL, Status VARCHAR(20) NOT NULL,
 ReviewedBy VARCHAR(255) NULL, ReviewedUtc DATETIME(6) NULL, INDEX ix_punch_review(Status),
 FOREIGN KEY(PunchId) REFERENCES hr_punches(Id) ON DELETE CASCADE
) ENGINE=InnoDB;
-- The module is renamed only while it still has its former default name.
UPDATE hr_access_records SET Name='Employees & job responsibilities' WHERE Page='modules' AND Code='employees' AND Name='Employees & job roles';
UPDATE hr_access_records SET Name='Shifts & companies' WHERE Page='modules' AND Code='attendance-setup' AND Name='Shifts & branches';
-- ===== Asset Inventory: the assets, and who had them from when until when =====
CREATE TABLE IF NOT EXISTS hr_assets (
 Id INT AUTO_INCREMENT PRIMARY KEY, Tag VARCHAR(40) NOT NULL UNIQUE, Name VARCHAR(120) NOT NULL, Category VARCHAR(100) NOT NULL, OfficeId INT NULL,
 Brand VARCHAR(100) NULL, Model VARCHAR(100) NULL, SerialNumber VARCHAR(100) NULL, PurchasedOn DATE NULL, Cost DECIMAL(12,2) NULL,
 Vendor VARCHAR(120) NULL, WarrantyUntil DATE NULL, `Condition` VARCHAR(20) NOT NULL, Status VARCHAR(20) NOT NULL, Notes VARCHAR(500) NULL,
 INDEX ix_asset_status(Status), INDEX ix_asset_serial(SerialNumber),
 FOREIGN KEY(OfficeId) REFERENCES hr_offices(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_asset_allocations (
 Id INT AUTO_INCREMENT PRIMARY KEY, AssetId INT NOT NULL, EmployeeId INT NOT NULL, GivenOn DATE NOT NULL, DueOn DATE NULL,
 ConditionOut VARCHAR(20) NOT NULL, Note VARCHAR(300) NULL, GivenBy VARCHAR(255) NOT NULL, ReturnedOn DATE NULL, ConditionIn VARCHAR(20) NULL,
 ReturnNote VARCHAR(300) NULL, ReturnedBy VARCHAR(255) NULL,
 FOREIGN KEY(AssetId) REFERENCES hr_assets(Id) ON DELETE RESTRICT, FOREIGN KEY(EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
-- Assets entered on employee pages until now move into the inventory once, as OLD-<number>, allocated to the same employee.
-- The former record is kept as archived, so a second run finds nothing to move.
START TRANSACTION;
INSERT INTO hr_assets (Tag,Name,Category,OfficeId,`Condition`,Status,Notes)
SELECT CONCAT('OLD-',r.Id),r.Name,COALESCE(NULLIF(r.Category,''),'Other'),e.OfficeId,'Good',IF(e.Id IS NULL,'Available','Allocated'),r.Description
FROM hr_access_records r LEFT JOIN hr_employees e ON e.Id=r.EmployeeId WHERE r.Page='asset-records' AND r.Archived=0;
INSERT INTO hr_asset_allocations (AssetId,EmployeeId,GivenOn,ConditionOut,GivenBy)
SELECT a.Id,r.EmployeeId,LEAST(DATE(COALESCE(r.EffectiveDate,r.CreatedAt)),CURRENT_DATE),'Good',r.CreatedBy
FROM hr_access_records r JOIN hr_assets a ON a.Tag=CONCAT('OLD-',r.Id) JOIN hr_employees e ON e.Id=r.EmployeeId WHERE r.Page='asset-records' AND r.Archived=0;
UPDATE hr_access_records r JOIN hr_assets a ON a.Tag=CONCAT('OLD-',r.Id) SET r.Archived=1 WHERE r.Page='asset-records' AND r.Archived=0;
COMMIT;
-- Asset Inventory is now part of Employees and contains allocation and return. The separate module is no longer offered.
UPDATE hr_access_records SET Category='Employees',Priority=12 WHERE Page='modules' AND Code='asset-inventory' AND Category='Asset Management';
SELECT 'WhitehatOne is up to date' AS result;
