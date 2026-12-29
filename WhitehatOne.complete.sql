-- WhitehatOne: the complete database in one file.
--
-- WARNING: THIS PERMANENTLY DELETES ALL WHITEHATONE DATA, EVERY TIME IT RUNS: employees, attendance, photos,
-- face enrollment, documents, companies, offices, shifts, roles, permissions and history.
-- It keeps only the Super Admin accounts with their passwords, and the SuperAdmin login role.
-- Then it creates every table again and adds the default modules.
--
--   1. Back up the database.
--   2. Select the WhitehatOne database and run this whole file.
-- It stops before deleting anything when there are accounts but no Super Admin who can sign in.
-- An empty database works as well. Tables that do not belong to WhitehatOne are not touched.

-- ===== 1. Login accounts =====
CREATE TABLE IF NOT EXISTS `AspNetRoles` (
    `Id` varchar(255) NOT NULL,
    `Name` varchar(256) NULL,
    `NormalizedName` varchar(256) NULL,
    `ConcurrencyStamp` longtext NULL,
    PRIMARY KEY (`Id`),
    UNIQUE KEY `RoleNameIndex` (`NormalizedName`)
);
CREATE TABLE IF NOT EXISTS `AspNetUsers` (
    `Id` varchar(255) NOT NULL,
    `UserName` varchar(256) NULL,
    `NormalizedUserName` varchar(256) NULL,
    `Email` varchar(256) NULL,
    `NormalizedEmail` varchar(256) NULL,
    `EmailConfirmed` tinyint(1) NOT NULL,
    `PasswordHash` longtext NULL,
    `SecurityStamp` longtext NULL,
    `ConcurrencyStamp` longtext NULL,
    `PhoneNumber` longtext NULL,
    `PhoneNumberConfirmed` tinyint(1) NOT NULL,
    `TwoFactorEnabled` tinyint(1) NOT NULL,
    `LockoutEnd` datetime(6) NULL,
    `LockoutEnabled` tinyint(1) NOT NULL,
    `AccessFailedCount` int NOT NULL,
    PRIMARY KEY (`Id`),
    KEY `EmailIndex` (`NormalizedEmail`),
    UNIQUE KEY `UserNameIndex` (`NormalizedUserName`)
);
CREATE TABLE IF NOT EXISTS `AspNetRoleClaims` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `RoleId` varchar(255) NOT NULL,
    `ClaimType` longtext NULL,
    `ClaimValue` longtext NULL,
    PRIMARY KEY (`Id`),
    KEY `IX_AspNetRoleClaims_RoleId` (`RoleId`),
    CONSTRAINT `FK_AspNetRoleClaims_AspNetRoles_RoleId` FOREIGN KEY (`RoleId`) REFERENCES `AspNetRoles` (`Id`) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS `AspNetUserClaims` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `UserId` varchar(255) NOT NULL,
    `ClaimType` longtext NULL,
    `ClaimValue` longtext NULL,
    PRIMARY KEY (`Id`),
    KEY `IX_AspNetUserClaims_UserId` (`UserId`),
    CONSTRAINT `FK_AspNetUserClaims_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS `AspNetUserLogins` (
    `LoginProvider` varchar(255) NOT NULL,
    `ProviderKey` varchar(255) NOT NULL,
    `ProviderDisplayName` longtext NULL,
    `UserId` varchar(255) NOT NULL,
    PRIMARY KEY (`LoginProvider`, `ProviderKey`),
    KEY `IX_AspNetUserLogins_UserId` (`UserId`),
    CONSTRAINT `FK_AspNetUserLogins_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS `AspNetUserRoles` (
    `UserId` varchar(255) NOT NULL,
    `RoleId` varchar(255) NOT NULL,
    PRIMARY KEY (`UserId`, `RoleId`),
    KEY `IX_AspNetUserRoles_RoleId` (`RoleId`),
    CONSTRAINT `FK_AspNetUserRoles_AspNetRoles_RoleId` FOREIGN KEY (`RoleId`) REFERENCES `AspNetRoles` (`Id`) ON DELETE CASCADE,
    CONSTRAINT `FK_AspNetUserRoles_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS `AspNetUserTokens` (
    `UserId` varchar(255) NOT NULL,
    `LoginProvider` varchar(255) NOT NULL,
    `Name` varchar(255) NOT NULL,
    `Value` longtext NULL,
    PRIMARY KEY (`UserId`, `LoginProvider`, `Name`),
    CONSTRAINT `FK_AspNetUserTokens_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE
);

-- ===== 2. Remove everything except the Super Admin accounts =====
DROP PROCEDURE IF EXISTS hr_reset;
DELIMITER //
CREATE PROCEDURE hr_reset()
BEGIN
    IF EXISTS(SELECT 1 FROM AspNetUsers) AND NOT EXISTS(
        SELECT 1 FROM AspNetUsers u JOIN AspNetUserRoles m ON m.UserId=u.Id JOIN AspNetRoles r ON r.Id=m.RoleId
        WHERE r.NormalizedName='SUPERADMIN' AND NOT EXISTS(SELECT 1 FROM AspNetUserClaims c WHERE c.UserId=u.Id
            AND c.ClaimType IN ('whitehatone:removed-employee','whitehatone:inactive-employee'))) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Nothing was deleted: no Super Admin account can sign in.';
    END IF;

    SET FOREIGN_KEY_CHECKS=0;
    DROP TABLE IF EXISTS hr_staff_documents;
    DROP TABLE IF EXISTS hr_employment_events;
    DROP TABLE IF EXISTS hr_access_audit;
    DROP TABLE IF EXISTS hr_access_records;
    DROP TABLE IF EXISTS hr_security_audit;
    DROP TABLE IF EXISTS hr_manual_entries;
    DROP TABLE IF EXISTS hr_punch_reviews;
    DROP TABLE IF EXISTS hr_attendance_corrections;
    DROP TABLE IF EXISTS hr_attendance_requests;
    DROP TABLE IF EXISTS hr_attendance_statuses;
    DROP TABLE IF EXISTS hr_face_audit;
    DROP TABLE IF EXISTS hr_punches;
    DROP TABLE IF EXISTS hr_employee_companies;
    DROP TABLE IF EXISTS hr_employee_details;
    DROP TABLE IF EXISTS hr_asset_allocations;
    DROP TABLE IF EXISTS hr_assets;
    DROP TABLE IF EXISTS hr_salary_recoveries;
    DROP TABLE IF EXISTS hr_payslips;
    DROP TABLE IF EXISTS hr_salary_runs;
    DROP TABLE IF EXISTS hr_salary_advances;
    DROP TABLE IF EXISTS hr_salary_adjustments;
    DROP TABLE IF EXISTS hr_salary_rates;
    DROP TABLE IF EXISTS hr_salary_rules;
    DROP TABLE IF EXISTS hr_leave_requests;
    DROP TABLE IF EXISTS hr_leave_adjustments;
    DROP TABLE IF EXISTS hr_leave_rules;
    DROP TABLE IF EXISTS hr_holiday_calendar;
    DROP TABLE IF EXISTS hr_leave_approvals;
    DROP TABLE IF EXISTS hr_leave_applications;
    DROP TABLE IF EXISTS hr_leave_ledger;
    DROP TABLE IF EXISTS hr_leave_entitlements;
    DROP TABLE IF EXISTS hr_leave_policies;
    DROP TABLE IF EXISTS hr_leave_types;
    DROP TABLE IF EXISTS hr_holidays;
    DROP TABLE IF EXISTS hr_payroll_run_lines;
    DROP TABLE IF EXISTS hr_payroll_runs;
    DROP TABLE IF EXISTS hr_payroll_periods;
    DROP TABLE IF EXISTS hr_employee_salaries;
    DROP TABLE IF EXISTS hr_payroll_structure_lines;
    DROP TABLE IF EXISTS hr_payroll_structures;
    DROP TABLE IF EXISTS hr_payroll_components;
    DROP TABLE IF EXISTS hr_payroll_audit;
    DROP TABLE IF EXISTS hr_statutory_rules;
    DROP TABLE IF EXISTS hr_performance_records;
    DROP TABLE IF EXISTS hr_performance_assignments;
    DROP TABLE IF EXISTS hr_performance_kpis;
    DROP TABLE IF EXISTS hr_kra_categories;
    DROP TABLE IF EXISTS hr_performance_cycles;
    DROP TABLE IF EXISTS hr_performance_pips;
    DROP TABLE IF EXISTS hr_work_approvals;
    DROP TABLE IF EXISTS hr_work_task_attachments;
    DROP TABLE IF EXISTS hr_work_task_comments;
    DROP TABLE IF EXISTS hr_work_task_history;
    DROP TABLE IF EXISTS hr_work_tasks;
    DROP TABLE IF EXISTS hr_work_task_categories;
    DROP TABLE IF EXISTS hr_work_project_members;
    DROP TABLE IF EXISTS hr_work_projects;
    DROP TABLE IF EXISTS hr_candidate_applications;
    DROP TABLE IF EXISTS hr_candidates;
    DROP TABLE IF EXISTS hr_recruitment_openings;
    DROP TABLE IF EXISTS hr_onboarding_checklists;
    DROP TABLE IF EXISTS hr_request_comments;
    DROP TABLE IF EXISTS hr_requests;
    DROP TABLE IF EXISTS hr_notifications;
    DROP TABLE IF EXISTS hr_organization_catalog;
    DROP TABLE IF EXISTS hr_employees;
    DROP TABLE IF EXISTS hr_job_roles;
    DROP TABLE IF EXISTS hr_offices;
    DROP TABLE IF EXISTS hr_shifts;
    SET FOREIGN_KEY_CHECKS=1;

    -- Claims, logins, tokens and role memberships of these accounts go with them.
    DELETE u FROM AspNetUsers u LEFT JOIN (
        SELECT m.UserId FROM AspNetUserRoles m JOIN AspNetRoles r ON r.Id=m.RoleId WHERE r.NormalizedName='SUPERADMIN'
    ) admins ON admins.UserId=u.Id WHERE admins.UserId IS NULL;
    DELETE FROM AspNetRoles WHERE NormalizedName IS NULL OR NormalizedName<>'SUPERADMIN';
END//
DELIMITER ;
CALL hr_reset();
DROP PROCEDURE hr_reset;
INSERT INTO AspNetRoles (Id,Name,NormalizedName,ConcurrencyStamp)
SELECT UUID(),'SuperAdmin','SUPERADMIN',UUID() FROM (SELECT 1 AS One) single WHERE NOT EXISTS (SELECT 1 FROM AspNetRoles WHERE NormalizedName='SUPERADMIN');

-- ===== 3. Tables =====
CREATE TABLE `hr_job_roles` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `Name` varchar(100) NOT NULL,
    UNIQUE KEY `IX_hr_job_roles_Name` (`Name`),
    PRIMARY KEY (`Id`)
);
CREATE TABLE `hr_offices` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `Name` longtext NOT NULL,
    `Latitude` double NOT NULL,
    `Longitude` double NOT NULL,
    `RadiusMeters` int NOT NULL,
    `Address` varchar(300) NULL,
    `City` varchar(100) NULL,
    `State` varchar(100) NULL,
    `PostalCode` varchar(12) NULL,
    `Active` tinyint(1) NOT NULL DEFAULT 1,
    PRIMARY KEY (`Id`)
);
CREATE TABLE `hr_shifts` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `Name` longtext NOT NULL,
    `Start` time NOT NULL,
    `GraceMinutes` int NOT NULL,
    `HalfDayMinutes` int NOT NULL,
    `FullDayMinutes` int NOT NULL,
    `MultiplePunches` tinyint(1) NOT NULL,
    `ClockInFrom` time NULL,
    `ClockInUntil` time NULL,
    PRIMARY KEY (`Id`)
);
CREATE TABLE `hr_employees` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `Email` longtext NOT NULL,
    `Name` longtext NOT NULL,
    `Department` longtext NOT NULL,
    `Designation` longtext NOT NULL,
    `OfficeId` int NOT NULL,
    `ShiftId` int NOT NULL,
    `UserId` varchar(255) NOT NULL,
    `JobRoleId` int NULL,
    `Revision` int NOT NULL,
    PRIMARY KEY (`Id`),
    UNIQUE KEY `IX_hr_employees_UserId` (`UserId`),
    KEY `IX_hr_employees_JobRoleId` (`JobRoleId`),
    KEY `IX_hr_employees_OfficeId` (`OfficeId`),
    KEY `IX_hr_employees_ShiftId` (`ShiftId`),
    CONSTRAINT `FK_hr_employees_hr_job_roles_JobRoleId` FOREIGN KEY (`JobRoleId`) REFERENCES `hr_job_roles` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_hr_employees_hr_offices_OfficeId` FOREIGN KEY (`OfficeId`) REFERENCES `hr_offices` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_hr_employees_hr_shifts_ShiftId` FOREIGN KEY (`ShiftId`) REFERENCES `hr_shifts` (`Id`) ON DELETE RESTRICT
);
CREATE TABLE hr_employee_details (
    EmployeeId int NOT NULL PRIMARY KEY,
    Code varchar(40) NULL UNIQUE,
    Mobile varchar(32) NULL,
    Manager varchar(100) NULL,
    EmploymentType varchar(50) NULL,
    Joined date NULL,
    BirthDate date NULL,
    Address varchar(300) NULL,
    EmergencyContact varchar(100) NULL,
    EmergencyPhone varchar(32) NULL,
    ProtectedFace longblob NULL,
    EnrolledUtc datetime(6) NULL,
    EnrolledBy longtext NULL,
    FOREIGN KEY (EmployeeId) REFERENCES hr_employees(Id) ON DELETE CASCADE
);
CREATE TABLE hr_employee_companies (
 EmployeeId INT PRIMARY KEY, Company VARCHAR(100) NOT NULL,
 FOREIGN KEY (EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE `hr_punches` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `EmployeeId` int NOT NULL,
    `Day` date NOT NULL,
    `CheckIn` tinyint(1) NOT NULL,
    `At` datetime(6) NOT NULL,
    `DistanceMeters` int NOT NULL,
    `RequestId` varchar(36) NOT NULL,
    `OfficeId` int NOT NULL,
    `ShiftId` int NOT NULL,
    `Photo` longblob NULL,
    PRIMARY KEY (`Id`),
    KEY `IX_hr_punches_Day_EmployeeId` (`Day`, `EmployeeId`),
    UNIQUE KEY `IX_hr_punches_EmployeeId_RequestId` (`EmployeeId`, `RequestId`),
    CONSTRAINT `FK_hr_punches_hr_employees_EmployeeId` FOREIGN KEY (`EmployeeId`) REFERENCES `hr_employees` (`Id`) ON DELETE RESTRICT
);
CREATE TABLE hr_manual_entries (
    Id int NOT NULL AUTO_INCREMENT PRIMARY KEY,
    PunchId int NOT NULL UNIQUE,
    ApprovedBy varchar(255) NOT NULL,
    Reason varchar(300) NOT NULL,
    FOREIGN KEY (PunchId) REFERENCES hr_punches(Id) ON DELETE CASCADE
);
CREATE TABLE hr_punch_reviews (
 Id INT AUTO_INCREMENT PRIMARY KEY, PunchId INT NOT NULL UNIQUE, Reason VARCHAR(300) NOT NULL, Status VARCHAR(20) NOT NULL,
 ReviewedBy VARCHAR(255) NULL, ReviewedUtc DATETIME(6) NULL, INDEX ix_punch_review(Status),
 FOREIGN KEY(PunchId) REFERENCES hr_punches(Id) ON DELETE CASCADE
) ENGINE=InnoDB;
CREATE TABLE hr_face_audit (
    Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY, EmployeeId INT NOT NULL,
    Actor VARCHAR(255) NOT NULL, Action VARCHAR(40) NOT NULL, Reason VARCHAR(300) NULL,
    AtUtc DATETIME(6) NOT NULL, INDEX (EmployeeId, AtUtc)
);
CREATE TABLE hr_attendance_corrections (
    Id int NOT NULL AUTO_INCREMENT PRIMARY KEY,
    PunchId int NOT NULL,
    OriginalAt datetime(6) NOT NULL,
    CorrectedAt datetime(6) NOT NULL,
    OriginalCheckIn tinyint(1) NOT NULL,
    CorrectedCheckIn tinyint(1) NOT NULL,
    Reason varchar(500) NOT NULL,
    RequestedBy varchar(255) NOT NULL,
    ApproverId varchar(255) NULL,
    Status varchar(20) NOT NULL,
    RequestedUtc datetime(6) NOT NULL,
    ApprovedUtc datetime(6) NULL,
    INDEX IX_attendance_correction_punch (PunchId),
    CONSTRAINT FK_attendance_correction_punch FOREIGN KEY (PunchId) REFERENCES hr_punches(Id) ON DELETE RESTRICT
);
CREATE TABLE hr_attendance_requests (
    Id int NOT NULL AUTO_INCREMENT PRIMARY KEY,
    EmployeeId int NOT NULL,
    Type varchar(40) NOT NULL,
    RequestDate date NOT NULL,
    RequestedPunchAt datetime(6) NULL,
    Reason varchar(500) NOT NULL,
    Status varchar(20) NOT NULL,
    SubmittedBy varchar(255) NOT NULL,
    ReviewedBy varchar(255) NULL,
    SubmittedUtc datetime(6) NOT NULL,
    ReviewedUtc datetime(6) NULL,
    INDEX IX_attendance_request_employee_date (EmployeeId, RequestDate),
    CONSTRAINT FK_attendance_request_employee FOREIGN KEY (EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
);
CREATE TABLE hr_attendance_statuses (
    Id int NOT NULL AUTO_INCREMENT PRIMARY KEY,
    Code varchar(40) NOT NULL UNIQUE,
    Name varchar(80) NOT NULL,
    Active tinyint(1) NOT NULL DEFAULT 1,
    Description varchar(500) NULL
);
CREATE TABLE hr_access_records (
 Id INT PRIMARY KEY AUTO_INCREMENT, OfficeId INT NULL, Page VARCHAR(32) NOT NULL, Name VARCHAR(120) NOT NULL,
 Code VARCHAR(64), Description VARCHAR(500), Company VARCHAR(100) NOT NULL,
 Priority INT NOT NULL DEFAULT 0, IsSystem BOOLEAN NOT NULL DEFAULT FALSE,
 Active BOOLEAN NOT NULL DEFAULT TRUE, Archived BOOLEAN NOT NULL DEFAULT FALSE,
 RoleId INT, PermissionId INT, ResponsibilityId INT, EmployeeId INT, ManagerId INT,
 Module VARCHAR(32), Action VARCHAR(16), Scope VARCHAR(24), Department VARCHAR(100),
 Designation VARCHAR(100), Category VARCHAR(100), Frequency VARCHAR(16), Outcome VARCHAR(500),
 Kpi VARCHAR(200), EffectiveDate DATETIME, Revision INT NOT NULL,
 CreatedBy VARCHAR(255) NOT NULL, UpdatedBy VARCHAR(255) NOT NULL, CreatedAt DATETIME(6) NOT NULL, UpdatedAt DATETIME(6) NOT NULL,
 UNIQUE KEY uq_access_code(Page,Company,Code), INDEX ix_access_list(Page,Archived,Name),
 INDEX ix_access_employee(EmployeeId,Page,Active,Archived),
 FOREIGN KEY(OfficeId) REFERENCES hr_offices(Id) ON DELETE RESTRICT,
 FOREIGN KEY(RoleId) REFERENCES hr_access_records(Id) ON DELETE RESTRICT,
 FOREIGN KEY(PermissionId) REFERENCES hr_access_records(Id) ON DELETE RESTRICT,
 FOREIGN KEY(ResponsibilityId) REFERENCES hr_access_records(Id) ON DELETE RESTRICT,
 FOREIGN KEY(EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT,
 FOREIGN KEY(ManagerId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE hr_access_audit (
 Id BIGINT PRIMARY KEY AUTO_INCREMENT, RecordId INT NOT NULL, Actor VARCHAR(255) NOT NULL,
 Operation VARCHAR(24) NOT NULL, At DATETIME(6) NOT NULL, BeforeJson LONGTEXT, AfterJson LONGTEXT NOT NULL,
 INDEX ix_access_audit(RecordId,Id), FOREIGN KEY(RecordId) REFERENCES hr_access_records(Id)
) ENGINE=InnoDB;
CREATE TABLE hr_staff_documents (
 RecordId INT PRIMARY KEY, Content LONGBLOB NOT NULL, FOREIGN KEY(RecordId) REFERENCES hr_access_records(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE hr_employment_events (
 Id BIGINT AUTO_INCREMENT PRIMARY KEY, EmployeeId INT NOT NULL, Actor VARCHAR(255) NOT NULL,
 At DATETIME(6) NOT NULL, Operation VARCHAR(64) NOT NULL, BeforeJson LONGTEXT, AfterJson LONGTEXT NOT NULL,
 INDEX ix_employment_events(EmployeeId,Id), FOREIGN KEY(EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE hr_security_audit (
 Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, EmployeeName VARCHAR(255) NULL,
 EmployeeCode VARCHAR(40) NULL, ActorUserId VARCHAR(64) NULL,
 Module VARCHAR(100) NOT NULL, Action VARCHAR(40) NOT NULL,
 Description VARCHAR(2000) NULL, EntityType VARCHAR(100) NULL, EntityId VARCHAR(100) NULL,
 Browser VARCHAR(100) NULL, Platform VARCHAR(100) NULL, IpAddress VARCHAR(45) NULL,
 Result VARCHAR(20) NULL, BeforeJsonRedacted VARCHAR(4000) NULL,
 AfterJsonRedacted VARCHAR(4000) NULL, AtUtc DATETIME(6) NOT NULL,
 ArchivedUtc DATETIME(6) NULL,
 INDEX ix_security_audit_at (AtUtc), INDEX ix_security_audit_module (Module)
) ENGINE=InnoDB;
-- Leave & Holidays (the same tables are in WhitehatOne.update.sql)
CREATE TABLE hr_leave_rules (
 Id INT AUTO_INCREMENT PRIMARY KEY, Company VARCHAR(100) NOT NULL, Name VARCHAR(100) NOT NULL, Paid BOOLEAN NOT NULL,
 DaysPerYear DECIMAL(6,1) NOT NULL, CarryForward DECIMAL(6,1) NOT NULL, MaxDays DECIMAL(6,1) NULL, HalfDay BOOLEAN NOT NULL,
 Prorate BOOLEAN NOT NULL, Description VARCHAR(500) NULL, Active BOOLEAN NOT NULL, FromYear INT NOT NULL,
 UNIQUE KEY uq_leave_rule(Company,Name)
) ENGINE=InnoDB;
CREATE TABLE hr_leave_requests (
 Id INT AUTO_INCREMENT PRIMARY KEY, EmployeeId INT NOT NULL, PolicyId INT NOT NULL, StartDate DATE NOT NULL, EndDate DATE NOT NULL,
 HalfDay BOOLEAN NOT NULL, Days DECIMAL(6,1) NOT NULL, Reason VARCHAR(500) NOT NULL, Status VARCHAR(20) NOT NULL,
 SubmittedBy VARCHAR(255) NOT NULL, SubmittedUtc DATETIME(6) NOT NULL, DecidedBy VARCHAR(255) NULL, DecidedUtc DATETIME(6) NULL,
 INDEX ix_leave_request(EmployeeId,StartDate), INDEX ix_leave_status(Status),
 FOREIGN KEY(EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT, FOREIGN KEY(PolicyId) REFERENCES hr_leave_rules(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE hr_leave_adjustments (
 Id INT AUTO_INCREMENT PRIMARY KEY, EmployeeId INT NOT NULL, PolicyId INT NOT NULL, Year INT NOT NULL, Days DECIMAL(6,1) NOT NULL,
 Reason VARCHAR(300) NOT NULL, Actor VARCHAR(255) NOT NULL, AtUtc DATETIME(6) NOT NULL,
 FOREIGN KEY(EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT, FOREIGN KEY(PolicyId) REFERENCES hr_leave_rules(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE hr_holiday_calendar (
 Id INT AUTO_INCREMENT PRIMARY KEY, Company VARCHAR(100) NOT NULL, Name VARCHAR(120) NOT NULL, Kind VARCHAR(20) NOT NULL,
 Day DATE NULL, Weekday INT NULL, INDEX ix_holiday(Company,Day)
) ENGINE=InnoDB;
-- Payroll: salary rules per company, salaries, advances, one-time amounts, monthly payrolls and payslips
CREATE TABLE hr_salary_rules (
 Id INT AUTO_INCREMENT PRIMARY KEY, Company VARCHAR(100) NOT NULL UNIQUE, BasicPercent DECIMAL(5,2) NOT NULL, HraPercent DECIMAL(5,2) NOT NULL,
 PfPercent DECIMAL(5,2) NOT NULL, PfCeiling DECIMAL(12,2) NULL, EsiPercent DECIMAL(5,2) NOT NULL, EsiLimit DECIMAL(12,2) NULL,
 ProfessionalTax DECIMAL(12,2) NOT NULL, DeductAbsence BOOLEAN NOT NULL
) ENGINE=InnoDB;
CREATE TABLE hr_salary_rates (
 Id INT AUTO_INCREMENT PRIMARY KEY, EmployeeId INT NOT NULL, FromMonth DATE NOT NULL, Monthly DECIMAL(12,2) NOT NULL,
 IncomeTax DECIMAL(12,2) NOT NULL, Note VARCHAR(300) NULL, UNIQUE KEY uq_salary_rate(EmployeeId,FromMonth),
 FOREIGN KEY(EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE hr_salary_adjustments (
 Id INT AUTO_INCREMENT PRIMARY KEY, EmployeeId INT NOT NULL, Month DATE NOT NULL, Kind VARCHAR(30) NOT NULL, Amount DECIMAL(12,2) NOT NULL,
 Reason VARCHAR(300) NOT NULL, Actor VARCHAR(255) NOT NULL, AtUtc DATETIME(6) NOT NULL, INDEX ix_salary_adjustment(Month,EmployeeId),
 FOREIGN KEY(EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE hr_salary_advances (
 Id INT AUTO_INCREMENT PRIMARY KEY, EmployeeId INT NOT NULL, GivenOn DATE NOT NULL, Amount DECIMAL(12,2) NOT NULL, Instalment DECIMAL(12,2) NOT NULL,
 FromMonth DATE NOT NULL, Reason VARCHAR(300) NOT NULL, Actor VARCHAR(255) NOT NULL, AtUtc DATETIME(6) NOT NULL,
 FOREIGN KEY(EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE hr_salary_runs (
 Id INT AUTO_INCREMENT PRIMARY KEY, Company VARCHAR(100) NOT NULL, Month DATE NOT NULL, Status VARCHAR(20) NOT NULL,
 Actor VARCHAR(255) NOT NULL, AtUtc DATETIME(6) NOT NULL, UNIQUE KEY uq_salary_run(Company,Month)
) ENGINE=InnoDB;
CREATE TABLE hr_payslips (
 Id INT AUTO_INCREMENT PRIMARY KEY, RunId INT NOT NULL, EmployeeId INT NOT NULL, Month DATE NOT NULL, Name VARCHAR(100) NOT NULL,
 Department VARCHAR(100) NOT NULL, Designation VARCHAR(100) NOT NULL, MonthDays INT NOT NULL, UnpaidDays DECIMAL(6,1) NOT NULL,
 UnpaidManual DECIMAL(6,1) NULL, Monthly DECIMAL(12,2) NOT NULL, Basic DECIMAL(12,2) NOT NULL, Hra DECIMAL(12,2) NOT NULL,
 Special DECIMAL(12,2) NOT NULL, Reimbursed DECIMAL(12,2) NOT NULL, Bonus DECIMAL(12,2) NOT NULL, Pf DECIMAL(12,2) NOT NULL,
 Esi DECIMAL(12,2) NOT NULL, ProfessionalTax DECIMAL(12,2) NOT NULL, IncomeTax DECIMAL(12,2) NOT NULL, Other DECIMAL(12,2) NOT NULL,
 Advance DECIMAL(12,2) NOT NULL, Net DECIMAL(12,2) NOT NULL, UNIQUE KEY uq_payslip(EmployeeId,Month),
 FOREIGN KEY(RunId) REFERENCES hr_salary_runs(Id) ON DELETE RESTRICT, FOREIGN KEY(EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE hr_salary_recoveries (
 Id INT AUTO_INCREMENT PRIMARY KEY, AdvanceId INT NOT NULL, PayslipId INT NOT NULL, Amount DECIMAL(12,2) NOT NULL,
 FOREIGN KEY(AdvanceId) REFERENCES hr_salary_advances(Id) ON DELETE RESTRICT, FOREIGN KEY(PayslipId) REFERENCES hr_payslips(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
-- ===== Asset Inventory: the assets, and who had them from when until when =====
CREATE TABLE hr_assets (
 Id INT AUTO_INCREMENT PRIMARY KEY, Tag VARCHAR(40) NOT NULL UNIQUE, Name VARCHAR(120) NOT NULL, Category VARCHAR(100) NOT NULL, OfficeId INT NULL,
 Brand VARCHAR(100) NULL, Model VARCHAR(100) NULL, SerialNumber VARCHAR(100) NULL, PurchasedOn DATE NULL, Cost DECIMAL(12,2) NULL,
 Vendor VARCHAR(120) NULL, WarrantyUntil DATE NULL, `Condition` VARCHAR(20) NOT NULL, Status VARCHAR(20) NOT NULL, Notes VARCHAR(500) NULL,
 INDEX ix_asset_status(Status), INDEX ix_asset_serial(SerialNumber),
 FOREIGN KEY(OfficeId) REFERENCES hr_offices(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE hr_asset_allocations (
 Id INT AUTO_INCREMENT PRIMARY KEY, AssetId INT NOT NULL, EmployeeId INT NOT NULL, GivenOn DATE NOT NULL, DueOn DATE NULL,
 ConditionOut VARCHAR(20) NOT NULL, Note VARCHAR(300) NULL, GivenBy VARCHAR(255) NOT NULL, ReturnedOn DATE NULL, ConditionIn VARCHAR(20) NULL,
 ReturnNote VARCHAR(300) NULL, ReturnedBy VARCHAR(255) NULL,
 FOREIGN KEY(AssetId) REFERENCES hr_assets(Id) ON DELETE RESTRICT, FOREIGN KEY(EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;

-- ===== 4. History cannot be changed, and every job change is recorded =====
CREATE TRIGGER hr_access_audit_no_update BEFORE UPDATE ON hr_access_audit FOR EACH ROW
 SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Access audit events are immutable';
CREATE TRIGGER hr_access_audit_no_delete BEFORE DELETE ON hr_access_audit FOR EACH ROW
 SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Access audit events are immutable';
CREATE TRIGGER hr_employee_job_history AFTER UPDATE ON hr_employees FOR EACH ROW
 INSERT INTO hr_employment_events(EmployeeId,Actor,At,Operation,BeforeJson,AfterJson)
 SELECT NEW.Id,CURRENT_USER(),UTC_TIMESTAMP(6),'employment-change',
 JSON_OBJECT('Department',OLD.Department,'Designation',OLD.Designation,'OfficeId',OLD.OfficeId,'ShiftId',OLD.ShiftId),
 JSON_OBJECT('Department',NEW.Department,'Designation',NEW.Designation,'OfficeId',NEW.OfficeId,'ShiftId',NEW.ShiftId)
 WHERE OLD.Department<>NEW.Department OR OLD.Designation<>NEW.Designation OR OLD.OfficeId<>NEW.OfficeId OR OLD.ShiftId<>NEW.ShiftId;

-- ===== 5. Default data =====
INSERT INTO hr_attendance_statuses (Code, Name, Active) VALUES
('Present','Present',1),('Absent','Absent',1),('HalfDay','Half Day',1),
('OnLeave','On Leave',1),('Holiday','Holiday',1),('WeeklyOff','Weekly Off',1),
('Late','Late',1),('WorkFromHome','Work From Home',1),('PendingVerification','Pending Verification',1);

INSERT INTO hr_access_records (Page,Name,Code,Description,Company,IsSystem,Revision,CreatedBy,UpdatedBy,CreatedAt,UpdatedAt) VALUES
('roles','Super Admin','SUPERADMIN','Full access to every module','WhitehatOne',TRUE,1,'setup','setup',UTC_TIMESTAMP(6),UTC_TIMESTAMP(6)),
('companies','WhitehatOne','WHO',NULL,'WhitehatOne',FALSE,1,'setup','setup',UTC_TIMESTAMP(6),UTC_TIMESTAMP(6));

-- Default modules. Category is the sidebar group and Priority the order inside it.
-- Dashboard, Modules, Roles and Permissions are always present, so they need no row here.
INSERT INTO hr_access_records (Page,Code,Name,Category,Priority,Company,Revision,CreatedBy,UpdatedBy,CreatedAt,UpdatedAt)
SELECT 'modules',d.Code,d.Name,d.Category,d.Priority,'WhitehatOne',1,'setup','setup',UTC_TIMESTAMP(6),UTC_TIMESTAMP(6) FROM (
 SELECT 'departments' AS Code,'Departments' AS Name,'Company Management' AS Category,2 AS Priority
 UNION ALL SELECT 'company-policies','Company policies','Company Management',3
 UNION ALL SELECT 'employees','Employees & job responsibilities','Employees',4
 UNION ALL SELECT 'workforce','Employee profiles','Employees',5
 UNION ALL SELECT 'hierarchy','Reporting hierarchy','Employees',6
 UNION ALL SELECT 'documents','Documents','Employees',7
 UNION ALL SELECT 'contacts','Emergency contacts','Employees',8
 UNION ALL SELECT 'transfers','Transfers','Employees',9
 UNION ALL SELECT 'promotions','Promotions','Employees',10
 UNION ALL SELECT 'employee-devices','Devices','Employees',11
 UNION ALL SELECT 'asset-inventory','Asset Inventory','Employees',12
 UNION ALL SELECT 'onboarding','Onboarding','Employees',13
 UNION ALL SELECT 'offboarding','Offboarding','Employees',14
 UNION ALL SELECT 'attendance','Attendance','Attendance',15
 UNION ALL SELECT 'attendance-setup','Shifts & companies','Attendance',16
 UNION ALL SELECT 'attendance-settings','Attendance Settings','Attendance',17
 UNION ALL SELECT 'leave-management','Leave Management','Leave & Holidays',18
 UNION ALL SELECT 'leave-policies','Leave Policies','Leave & Holidays',19
 UNION ALL SELECT 'holiday-calendar','Holiday Calendar','Leave & Holidays',20
 UNION ALL SELECT 'salary-structures','Salary Structures','Payroll',21
 UNION ALL SELECT 'payroll-processing','Payroll Processing','Payroll',22
 UNION ALL SELECT 'reimbursements-adjustments','Reimbursements & Adjustments','Payroll',23
 UNION ALL SELECT 'goals-kpis','Goals & KPIs','Performance Management',24
 UNION ALL SELECT 'performance-reviews','Performance Reviews','Performance Management',25
 UNION ALL SELECT 'appraisals','Appraisals','Performance Management',26
 UNION ALL SELECT 'hr-reports','HR Reports','Reports',27
 UNION ALL SELECT 'attendance-leave-reports','Attendance & Leave Reports','Reports',28
 UNION ALL SELECT 'payroll-reports','Payroll Reports','Reports',29
) d;
SELECT 'WhitehatOne is ready' AS result;
