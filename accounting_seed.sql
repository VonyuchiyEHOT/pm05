INSERT IGNORE INTO legal_forms(id,code,name) VALUES
(1,'OOO','Общество с ограниченной ответственностью'),
(2,'AO','Акционерное общество'),
(3,'IP','Индивидуальный предприниматель'),
(4,'SELF','Самозанятый');

INSERT IGNORE INTO tax_systems(id,code,name,description) VALUES
(1,'OSNO','Общая','Общая система налогообложения'),
(2,'USN','УСН','Упрощённая система налогообложения');

INSERT IGNORE INTO contact_types(id,code,name) VALUES
(1,'PHONE','Телефон'),
(2,'EMAIL','Электронная почта');

INSERT IGNORE INTO vat_rates(id,code,title,rate_percent,calculation,numerator,denominator) VALUES
(1,'NO_VAT','Без НДС',0,'exempt',0,1),
(2,'VAT_0','0%',0,'direct',0,100),
(3,'VAT_5','5%',5,'direct',5,100),
(4,'VAT_5_105','5/105',5,'included',5,105),
(5,'VAT_7','7%',7,'direct',7,100),
(6,'VAT_7_107','7/107',7,'included',7,107),
(7,'VAT_10','10%',10,'direct',10,100),
(8,'VAT_10_110','10/110',10,'included',10,110),
(9,'VAT_22','22%',22,'direct',22,100),
(10,'VAT_22_122','22/122',22,'included',22,122);

INSERT IGNORE INTO organizations(id,name,inn,address,responsible_person,legal_form_id,is_own,opening_cash_balance) VALUES
(1,'ООО «Учебная мебельная фабрика»','7700000000','г. Москва, ул. Учебная, д. 1','Коротков Константин',1,TRUE,100000.00);

INSERT IGNORE INTO organization_contacts(id,organization_id,contact_type_id,value,is_primary) VALUES
(1,1,1,'+7 (495) 000-00-00',TRUE),
(2,1,2,'office@example.test',TRUE);

INSERT IGNORE INTO organization_tax_systems(id,organization_id,tax_system_id,effective_from,effective_to) VALUES
(1,1,2,'2024-01-01','2024-12-31'),
(2,1,1,'2025-01-01',NULL);

INSERT IGNORE INTO product_prices(id,product_id,price_gross,vat_rate_id,valid_from) VALUES
(1,1,15000.00,10,'2026-01-01'),
(2,2,1200.00,10,'2026-01-01');
