CREATE TABLE IF NOT EXISTS legal_forms(id INT PRIMARY KEY,code VARCHAR(20) NOT NULL UNIQUE,name VARCHAR(100) NOT NULL);

CREATE TABLE IF NOT EXISTS tax_systems(id INT PRIMARY KEY,code VARCHAR(20) NOT NULL UNIQUE,name VARCHAR(100) NOT NULL,description VARCHAR(255));

CREATE TABLE IF NOT EXISTS vat_rates(
 id INT PRIMARY KEY,
 code VARCHAR(20) NOT NULL UNIQUE,
 title VARCHAR(30) NOT NULL,
 rate_percent DECIMAL(5,2) NOT NULL,
 calculation ENUM('direct','included','exempt') NOT NULL,
 numerator DECIMAL(8,2) NOT NULL DEFAULT 0,
 denominator DECIMAL(8,2) NOT NULL DEFAULT 1,
 CHECK(rate_percent>=0 AND numerator>=0 AND denominator>0)
);

CREATE TABLE IF NOT EXISTS contact_types(id INT PRIMARY KEY,code VARCHAR(20) NOT NULL UNIQUE,name VARCHAR(100) NOT NULL);

CREATE TABLE IF NOT EXISTS organizations(
 id INT AUTO_INCREMENT PRIMARY KEY,
 name VARCHAR(200) NOT NULL,
 inn VARCHAR(20) NULL UNIQUE,
 address VARCHAR(300) NOT NULL,
 responsible_person VARCHAR(160) NOT NULL,
 legal_form_id INT NOT NULL,
 is_own BOOLEAN NOT NULL DEFAULT FALSE,
 opening_cash_balance DECIMAL(14,2) NOT NULL DEFAULT 0,
 FOREIGN KEY(legal_form_id) REFERENCES legal_forms(id)
);

CREATE TABLE IF NOT EXISTS organization_contacts(
 id INT AUTO_INCREMENT PRIMARY KEY,
 organization_id INT NOT NULL,
 contact_type_id INT NOT NULL,
 value VARCHAR(200) NOT NULL,
 is_primary BOOLEAN NOT NULL DEFAULT FALSE,
 UNIQUE(organization_id,contact_type_id,value),
 FOREIGN KEY(organization_id) REFERENCES organizations(id) ON DELETE CASCADE,
 FOREIGN KEY(contact_type_id) REFERENCES contact_types(id)
);

CREATE TABLE IF NOT EXISTS organization_tax_systems(
 id INT AUTO_INCREMENT PRIMARY KEY,
 organization_id INT NOT NULL,
 tax_system_id INT NOT NULL,
 effective_from DATE NOT NULL,
 effective_to DATE NULL,
 UNIQUE(organization_id,effective_from),
 CHECK(effective_to IS NULL OR effective_to>effective_from),
 FOREIGN KEY(organization_id) REFERENCES organizations(id) ON DELETE CASCADE,
 FOREIGN KEY(tax_system_id) REFERENCES tax_systems(id)
);

CREATE TABLE IF NOT EXISTS purchase_receipts(
 id INT AUTO_INCREMENT PRIMARY KEY,
 doc_no VARCHAR(40) NOT NULL UNIQUE,
 doc_date DATE NOT NULL,
 supplier_id VARCHAR(32) NOT NULL,
 total_net DECIMAL(14,2) NOT NULL DEFAULT 0,
 total_vat DECIMAL(14,2) NOT NULL DEFAULT 0,
 total_gross DECIMAL(14,2) NOT NULL DEFAULT 0,
 created_by INT NULL,
 FOREIGN KEY(supplier_id) REFERENCES customers(id),
 FOREIGN KEY(created_by) REFERENCES users(id)
);

CREATE TABLE IF NOT EXISTS purchase_receipt_lines(
 id INT AUTO_INCREMENT PRIMARY KEY,
 receipt_id INT NOT NULL,
 line_no INT NOT NULL,
 material_id INT NOT NULL,
 quantity DECIMAL(14,6) NOT NULL CHECK(quantity>0),
 unit_price_gross DECIMAL(14,4) NOT NULL CHECK(unit_price_gross>=0),
 vat_rate_id INT NOT NULL,
 amount_gross DECIMAL(14,2) NOT NULL CHECK(amount_gross>=0),
 amount_net DECIMAL(14,2) NOT NULL CHECK(amount_net>=0),
 vat_amount DECIMAL(14,2) NOT NULL CHECK(vat_amount>=0),
 UNIQUE(receipt_id,line_no),
 FOREIGN KEY(receipt_id) REFERENCES purchase_receipts(id) ON DELETE CASCADE,
 FOREIGN KEY(material_id) REFERENCES materials(id),
 FOREIGN KEY(vat_rate_id) REFERENCES vat_rates(id)
);

CREATE TABLE IF NOT EXISTS supplier_payments(
 id INT AUTO_INCREMENT PRIMARY KEY,
 doc_no VARCHAR(40) NOT NULL UNIQUE,
 payment_date DATE NOT NULL,
 supplier_id VARCHAR(32) NOT NULL,
 receipt_id INT NULL,
 amount DECIMAL(14,2) NOT NULL CHECK(amount>0),
 created_by INT NULL,
 FOREIGN KEY(supplier_id) REFERENCES customers(id),
 FOREIGN KEY(receipt_id) REFERENCES purchase_receipts(id),
 FOREIGN KEY(created_by) REFERENCES users(id)
);

CREATE TABLE IF NOT EXISTS product_prices(
 id INT AUTO_INCREMENT PRIMARY KEY,
 product_id INT NOT NULL,
 price_gross DECIMAL(14,2) NOT NULL CHECK(price_gross>=0),
 vat_rate_id INT NOT NULL,
 valid_from DATE NOT NULL,
 UNIQUE(product_id,valid_from),
 FOREIGN KEY(product_id) REFERENCES products(id),
 FOREIGN KEY(vat_rate_id) REFERENCES vat_rates(id)
);

CREATE TABLE IF NOT EXISTS order_discounts(
 order_id INT PRIMARY KEY,
 discount_percent DECIMAL(5,2) NOT NULL DEFAULT 0 CHECK(discount_percent>=0 AND discount_percent<=100),
 FOREIGN KEY(order_id) REFERENCES orders(id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS sales(
 id INT AUTO_INCREMENT PRIMARY KEY,
 doc_no VARCHAR(40) NOT NULL UNIQUE,
 sale_date DATE NOT NULL,
 order_id INT NOT NULL UNIQUE,
 customer_id VARCHAR(32) NOT NULL,
 discount_percent DECIMAL(5,2) NOT NULL DEFAULT 0,
 total_net DECIMAL(14,2) NOT NULL DEFAULT 0,
 total_vat DECIMAL(14,2) NOT NULL DEFAULT 0,
 total_gross DECIMAL(14,2) NOT NULL DEFAULT 0,
 created_by INT NULL,
 FOREIGN KEY(order_id) REFERENCES orders(id),
 FOREIGN KEY(customer_id) REFERENCES customers(id),
 FOREIGN KEY(created_by) REFERENCES users(id)
);

CREATE TABLE IF NOT EXISTS sales_lines(
 id INT AUTO_INCREMENT PRIMARY KEY,
 sale_id INT NOT NULL,
 line_no INT NOT NULL,
 product_id INT NOT NULL,
 quantity INT NOT NULL CHECK(quantity>0),
 list_price_gross DECIMAL(14,2) NOT NULL CHECK(list_price_gross>=0),
 discount_percent DECIMAL(5,2) NOT NULL DEFAULT 0,
 vat_rate_id INT NOT NULL,
 amount_gross DECIMAL(14,2) NOT NULL CHECK(amount_gross>=0),
 amount_net DECIMAL(14,2) NOT NULL CHECK(amount_net>=0),
 vat_amount DECIMAL(14,2) NOT NULL CHECK(vat_amount>=0),
 UNIQUE(sale_id,line_no),
 FOREIGN KEY(sale_id) REFERENCES sales(id) ON DELETE CASCADE,
 FOREIGN KEY(product_id) REFERENCES products(id),
 FOREIGN KEY(vat_rate_id) REFERENCES vat_rates(id)
);

CREATE TABLE IF NOT EXISTS customer_payments(
 id INT AUTO_INCREMENT PRIMARY KEY,
 doc_no VARCHAR(40) NOT NULL UNIQUE,
 payment_date DATE NOT NULL,
 customer_id VARCHAR(32) NOT NULL,
 kind ENUM('Аванс','Оплата') NOT NULL,
 sale_id INT NULL,
 amount DECIMAL(14,2) NOT NULL CHECK(amount>0),
 vat_rate_id INT NULL,
 vat_amount DECIMAL(14,2) NOT NULL DEFAULT 0 CHECK(vat_amount>=0),
 created_by INT NULL,
 CHECK(vat_amount<=amount),
 FOREIGN KEY(customer_id) REFERENCES customers(id),
 FOREIGN KEY(sale_id) REFERENCES sales(id) ON DELETE SET NULL,
 FOREIGN KEY(vat_rate_id) REFERENCES vat_rates(id),
 FOREIGN KEY(created_by) REFERENCES users(id)
);

CREATE TABLE IF NOT EXISTS advance_applications(
 id INT AUTO_INCREMENT PRIMARY KEY,
 payment_id INT NOT NULL,
 sale_id INT NOT NULL,
 amount DECIMAL(14,2) NOT NULL CHECK(amount>0),
 vat_amount DECIMAL(14,2) NOT NULL DEFAULT 0 CHECK(vat_amount>=0),
 UNIQUE(payment_id,sale_id),
 FOREIGN KEY(payment_id) REFERENCES customer_payments(id) ON DELETE CASCADE,
 FOREIGN KEY(sale_id) REFERENCES sales(id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS material_writeoffs(
 id INT AUTO_INCREMENT PRIMARY KEY,
 order_id INT NOT NULL,
 receipt_line_id INT NOT NULL,
 quantity DECIMAL(14,6) NOT NULL CHECK(quantity>0),
 writeoff_date DATE NOT NULL,
 amount_gross DECIMAL(14,2) NOT NULL CHECK(amount_gross>=0),
 amount_net DECIMAL(14,2) NOT NULL CHECK(amount_net>=0),
 vat_amount DECIMAL(14,2) NOT NULL CHECK(vat_amount>=0),
 created_by INT NULL,
 FOREIGN KEY(order_id) REFERENCES orders(id) ON DELETE CASCADE,
 FOREIGN KEY(receipt_line_id) REFERENCES purchase_receipt_lines(id),
 FOREIGN KEY(created_by) REFERENCES users(id)
);
