-- WhitehatOne: adds what is new to a database that is already in use.
-- It never deletes or changes existing data and can be run more than once.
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
SELECT 'WhitehatOne is up to date' AS result;
