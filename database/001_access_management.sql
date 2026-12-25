-- Apply after attendance.sql in the Identity database using a migration account.
CREATE TABLE IF NOT EXISTS hr_employee_companies (
 EmployeeId INT PRIMARY KEY, Company VARCHAR(100) NOT NULL,
 FOREIGN KEY (EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
INSERT INTO hr_employee_companies (EmployeeId,Company)
SELECT e.Id,'WhitehatOne' FROM hr_employees e LEFT JOIN hr_employee_companies c ON c.EmployeeId=e.Id
WHERE c.EmployeeId IS NULL;
CREATE TABLE IF NOT EXISTS hr_access_records (
 Id INT PRIMARY KEY AUTO_INCREMENT, Page VARCHAR(32) NOT NULL, Name VARCHAR(120) NOT NULL,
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
 FOREIGN KEY(RoleId) REFERENCES hr_access_records(Id) ON DELETE RESTRICT,
 FOREIGN KEY(PermissionId) REFERENCES hr_access_records(Id) ON DELETE RESTRICT,
 FOREIGN KEY(ResponsibilityId) REFERENCES hr_access_records(Id) ON DELETE RESTRICT,
 FOREIGN KEY(EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT,
 FOREIGN KEY(ManagerId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_access_audit (
 Id BIGINT PRIMARY KEY AUTO_INCREMENT, RecordId INT NOT NULL, Actor VARCHAR(255) NOT NULL,
 Operation VARCHAR(24) NOT NULL, At DATETIME(6) NOT NULL, BeforeJson LONGTEXT, AfterJson LONGTEXT NOT NULL,
 INDEX ix_access_audit(RecordId,Id), FOREIGN KEY(RecordId) REFERENCES hr_access_records(Id)
) ENGINE=InnoDB;
-- Use a runtime DB principal without DDL, TRIGGER or DROP privileges.
DROP TRIGGER IF EXISTS hr_access_audit_no_update;
CREATE TRIGGER hr_access_audit_no_update BEFORE UPDATE ON hr_access_audit FOR EACH ROW
 SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Access audit events are immutable';
DROP TRIGGER IF EXISTS hr_access_audit_no_delete;
CREATE TRIGGER hr_access_audit_no_delete BEFORE DELETE ON hr_access_audit FOR EACH ROW
 SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Access audit events are immutable';
INSERT INTO hr_access_records(Page,Name,Code,Description,Company,IsSystem,Revision,CreatedBy,UpdatedBy,CreatedAt,UpdatedAt)
SELECT 'roles','Super Admin','SUPERADMIN','Protected Identity administrator','WhitehatOne',TRUE,1,'migration','migration',UTC_TIMESTAMP(6),UTC_TIMESTAMP(6)
WHERE NOT EXISTS (SELECT 1 FROM hr_access_records WHERE Page='roles' AND Company='WhitehatOne' AND Code='SUPERADMIN');
