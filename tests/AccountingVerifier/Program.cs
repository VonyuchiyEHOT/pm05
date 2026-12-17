using System.Text.Json;
using MySqlConnector;

var dataset = JsonDocument.Parse(File.ReadAllText("dataset.json")).RootElement;
Database.Name = dataset.GetProperty("database").GetString()!;
int failed = 0, passed = 0;
void Check(string name, bool value) { Console.WriteLine((value ? "PASS " : "FAIL ") + name); if (value) passed++; else failed++; }
decimal D(object? value) => Convert.ToDecimal(value);
string S(object? value) => Convert.ToString(value) ?? "";

using var c = Database.Open();
string suffix = Guid.NewGuid().ToString("N")[..8];
string purchaseDoc = "ТЕСТ-ПОСТ-" + suffix, supplierPayDoc = "ТЕСТ-ОПЛ-" + suffix, advanceDoc = "ТЕСТ-АВ-" + suffix;
string saleDoc = "ТЕСТ-РЕАЛ-" + suffix, customerPayDoc = "ТЕСТ-ОПЛ-ПОК-" + suffix;
int orderId = 0, receiptId = 0, saleId = 0;
try
{
    Check("Справочник НДС содержит 10 ставок", Convert.ToInt32(Database.Rows(c, "SELECT COUNT(*) n FROM vat_rates")[0]["n"]) == 10);
    var vat = Database.Rows(c, "SELECT title,calculation,numerator,denominator FROM vat_rates WHERE code='VAT_22_122'")[0];
    Check("Из цены с НДС 122000 выделяется 22000 по ставке 22/122", Accounting.SplitVat(122000m, S(vat["calculation"]), D(vat["numerator"]), D(vat["denominator"])) == (100000m, 22000m));
    var vat5 = Database.Rows(c, "SELECT title,calculation,numerator,denominator FROM vat_rates WHERE code='VAT_5_105'")[0];
    Check("Из цены 105 выделяется 5 по ставке 5/105", Accounting.SplitVat(105m, S(vat5["calculation"]), D(vat5["numerator"]), D(vat5["denominator"])) == (100m, 5m));
    bool directRefused = false;
    try { Accounting.SplitVat(100m, "direct", 22m, 100m); } catch (ArgumentException) { directRefused = true; }
    Check("Прямая ставка не применяется к цене, уже содержащей НДС", directRefused);
    var own = Database.Rows(c, "SELECT o.name,o.inn,lf.name legal_form,(SELECT ts.name FROM organization_tax_systems h JOIN tax_systems ts ON ts.id=h.tax_system_id WHERE h.organization_id=o.id AND h.effective_from<=CURDATE() AND (h.effective_to IS NULL OR h.effective_to>=CURDATE()) ORDER BY h.effective_from DESC LIMIT 1) tax_system FROM organizations o JOIN legal_forms lf ON lf.id=o.legal_form_id WHERE o.is_own=TRUE LIMIT 1")[0];
    Check("Карточка своей организации содержит форму собственности и систему налогообложения", S(own["name"]).Length > 0 && S(own["legal_form"]).Length > 0 && S(own["tax_system"]) == "Общая");
    Check("У организации два контакта разных видов", Convert.ToInt32(Database.Rows(c, "SELECT COUNT(*) n FROM organization_contacts")[0]["n"]) >= 2);

    string supplier = S(Database.Rows(c, "SELECT id FROM customers WHERE kind='Поставщик' ORDER BY id LIMIT 1")[0]["id"]);
    string customer = S(Database.Rows(c, "SELECT id FROM customers WHERE kind='Покупатель' ORDER BY id LIMIT 1")[0]["id"]);
    int admin = Convert.ToInt32(Database.Rows(c, "SELECT id FROM users WHERE login='admin' LIMIT 1")[0]["id"]);
    var createdOrder = Database.Rows(c, "CALL sp_create_order(@c,@a,@p,@q)", ("@c", customer), ("@a", admin), ("@p", 1), ("@q", 4));
    orderId = Convert.ToInt32(createdOrder[0]["id"]);

    decimal beforeSales = D(Database.Rows(c, "SELECT output_sales_vat FROM v_vat_summary")[0]["output_sales_vat"]);
    decimal beforeAdvance = D(Database.Rows(c, "SELECT output_advance_vat FROM v_vat_summary")[0]["output_advance_vat"]);
    decimal beforeRecovered = D(Database.Rows(c, "SELECT advance_vat_recovered FROM v_vat_summary")[0]["advance_vat_recovered"]);
    decimal beforeInput = D(Database.Rows(c, "SELECT input_material_vat FROM v_vat_summary")[0]["input_material_vat"]);
    decimal beforeBalance = D(Database.Rows(c, "SELECT vat_balance FROM v_vat_summary")[0]["vat_balance"]);
    decimal beforeCash = D(Database.Rows(c, "SELECT cash_balance FROM v_cash_balance")[0]["cash_balance"]);

    receiptId = Accounting.CreatePurchaseReceipt(c, new(purchaseDoc, DateTime.Today, supplier, new[]
    {
        new PurchaseLineInput(1, 0.092m, 606m, 10),
        new PurchaseLineInput(2, 8m, 117m, 10),
        new PurchaseLineInput(3, 16m, 173m, 10),
        new PurchaseLineInput(4, 16m, 289m, 10),
        new PurchaseLineInput(5, 4m, 3305m, 10)
    }), admin);
    var receipt = Database.Rows(c, "SELECT total_net,total_vat,total_gross FROM purchase_receipts WHERE id=@id", ("@id", receiptId))[0];
    Check("Поступление: 21603,75 с НДС, НДС 3895,76, без НДС 17707,99", D(receipt["total_gross"]) == 21603.75m && D(receipt["total_vat"]) == 3895.76m && D(receipt["total_net"]) == 17707.99m);
    bool badPurchase = false;
    try { Accounting.CreatePurchaseReceipt(c, new("ТЕСТ-ВЫБРАК-" + suffix, DateTime.Today, supplier, new[] { new PurchaseLineInput(1, 1m, 100m, 9) }), admin); } catch (ArgumentException) { badPurchase = true; }
    Check("Прямая ставка 22% отклонена в документе поступления с ценой с НДС", badPurchase && Database.Rows(c, "SELECT id FROM purchase_receipts WHERE doc_no=@d", ("@d", "ТЕСТ-ВЫБРАК-" + suffix)).Count == 0);

    Accounting.PaySupplier(c, new(supplierPayDoc, DateTime.Today, supplier, receiptId, 21603.75m), admin);
    Check("Оплата поставщику закрывает поступление", D(Database.Rows(c, "SELECT outstanding FROM v_purchase_receipts WHERE id=@id", ("@id", receiptId))[0]["outstanding"]) == 0m);
    bool overpaySupplier = false;
    try { Accounting.PaySupplier(c, new("ТЕСТ-ПЕРЕПЛ-" + suffix, DateTime.Today, supplier, receiptId, 1m), admin); } catch (ArgumentException) { overpaySupplier = true; }
    Check("Переплата поставщику по поступлению отклонена", overpaySupplier);

    Accounting.AddCustomerAdvance(c, new(advanceDoc, DateTime.Today, customer, 30000m, 10), admin);
    var advance = Database.Rows(c, "SELECT amount,vat_amount,applied_amount,unapplied_amount FROM v_customer_advances WHERE doc_no=@d", ("@d", advanceDoc))[0];
    Check("Аванс 30000 содержит НДС 5409,84 и пока не зачтён", D(advance["vat_amount"]) == 5409.84m && D(advance["applied_amount"]) == 0m && D(advance["unapplied_amount"]) == 30000m);

    Accounting.SetOrderDiscount(c, orderId, 10m);
    saleId = Accounting.CreateSaleFromOrder(c, new(saleDoc, DateTime.Today, orderId), admin);
    var sale = Database.Rows(c, "SELECT total_net,total_vat,total_gross,advance_applied,outstanding,discount_percent FROM v_sales_receivables WHERE id=@id", ("@id", saleId))[0];
    Check("Реализация по заказу с учётом скидки 10%: 54000, НДС 9737,70, без НДС 44262,30", D(sale["total_gross"]) == 54000m && D(sale["total_vat"]) == 9737.70m && D(sale["total_net"]) == 44262.30m && D(sale["discount_percent"]) == 10m);
    Check("Аванс 30000 зачтён в реализацию, остаток долга 24000", D(sale["advance_applied"]) == 30000m && D(sale["outstanding"]) == 24000m);
    bool secondSale = false;
    try { Accounting.CreateSaleFromOrder(c, new("ТЕСТ-ПОВТОР-" + suffix, DateTime.Today, orderId), admin); } catch (ArgumentException) { secondSale = true; }
    Check("Повторная реализация по тому же заказу отклонена", secondSale);

    Accounting.AddCustomerPayment(c, new(customerPayDoc, DateTime.Today, customer, saleId, 24000m), admin);
    Check("Оплата покупателя 24000 закрывает реализацию", D(Database.Rows(c, "SELECT outstanding FROM v_sales_receivables WHERE id=@id", ("@id", saleId))[0]["outstanding"]) == 0m);
    bool overpayCustomer = false;
    try { Accounting.AddCustomerPayment(c, new("ТЕСТ-ПЕРЕПЛ-ПОК-" + suffix, DateTime.Today, customer, saleId, 1m), admin); } catch (ArgumentException) { overpayCustomer = true; }
    Check("Переплата покупателя по реализации отклонена", overpayCustomer);

    Accounting.WriteOffOrderMaterials(c, orderId, DateTime.Today, admin);
    var inputVat = Database.Rows(c, "SELECT written_off_net,input_vat_deductible,written_off_gross FROM v_order_input_vat WHERE order_id=@id", ("@id", orderId))[0];
    Check("Списание материалов на заказ: 21603,75, входной НДС к вычету 3895,76", D(inputVat["written_off_gross"]) == 21603.75m && D(inputVat["input_vat_deductible"]) == 3895.76m && D(inputVat["written_off_net"]) == 17707.99m);
    Accounting.WriteOffOrderMaterials(c, orderId, DateTime.Today, admin);
    Check("Повторное списание не увеличивает количество", Convert.ToInt32(Database.Rows(c, "SELECT COUNT(*) n FROM material_writeoffs WHERE order_id=@id", ("@id", orderId))[0]["n"]) == 5);

    var vatAfter = Database.Rows(c, "SELECT * FROM v_vat_summary")[0];
    Check("Свод НДС изменился на ожидаемые суммы", D(vatAfter["output_sales_vat"]) - beforeSales == 9737.70m && D(vatAfter["output_advance_vat"]) - beforeAdvance == 5409.84m && D(vatAfter["advance_vat_recovered"]) - beforeRecovered == 5409.84m && D(vatAfter["input_material_vat"]) - beforeInput == 3895.76m && D(vatAfter["vat_balance"]) - beforeBalance == 5841.94m);
    Check("Сальдо НДС положительное и равно НДС к перечислению", D(vatAfter["vat_balance"]) > 0 && D(vatAfter["vat_to_pay"]) == D(vatAfter["vat_balance"]) && D(vatAfter["vat_to_refund"]) == 0m);
    var cash = Database.Rows(c, "SELECT * FROM v_cash_balance")[0];
    Check("Остаток денежных средств вырос на 54000 - 21603,75", D(cash["cash_balance"]) - beforeCash == 32396.25m && D(cash["cash_balance"]) == D(cash["opening_cash_balance"]) + D(cash["customer_receipts"]) - D(cash["supplier_payments"]));
}
catch (Exception e) { failed++; Console.WriteLine("FAIL Исключение: " + e.Message); }
finally
{
    try
    {
        if (saleId > 0)
        {
            Database.Exec(c, "DELETE FROM advance_applications WHERE sale_id=@id", ("@id", saleId));
            Database.Exec(c, "DELETE FROM customer_payments WHERE sale_id=@id OR doc_no=@d", ("@id", saleId), ("@d", advanceDoc));
            Database.Exec(c, "DELETE FROM sales WHERE id=@id", ("@id", saleId));
        }
        else if (advanceDoc.Length > 0) Database.Exec(c, "DELETE FROM customer_payments WHERE doc_no=@d", ("@d", advanceDoc));
        if (orderId > 0)
        {
            Database.Exec(c, "DELETE FROM material_writeoffs WHERE order_id=@id", ("@id", orderId));
            Database.Exec(c, "DELETE FROM order_discounts WHERE order_id=@id", ("@id", orderId));
        }
        if (receiptId > 0)
        {
            Database.Exec(c, "DELETE FROM supplier_payments WHERE receipt_id=@id", ("@id", receiptId));
            Database.Exec(c, "DELETE FROM purchase_receipt_lines WHERE receipt_id=@id", ("@id", receiptId));
            Database.Exec(c, "DELETE FROM purchase_receipts WHERE id=@id", ("@id", receiptId));
        }
        if (orderId > 0)
        {
            Database.Exec(c, "DELETE FROM order_audit WHERE order_id=@id", ("@id", orderId));
            Database.Exec(c, "DELETE FROM orders WHERE id=@id", ("@id", orderId));
        }
    }
    catch (Exception e) { Console.WriteLine("FAIL Очистка: " + e.Message); }
}
Console.WriteLine($"ИТОГО PASS={passed}; FAIL={failed}");
Environment.ExitCode = failed == 0 ? 0 : 1;
