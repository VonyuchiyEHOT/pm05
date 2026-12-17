using MySqlConnector;

public record PurchaseLineInput(int MaterialId,decimal Quantity,decimal UnitPriceGross,int VatRateId);
public record PurchaseInput(string DocNo,DateTime DocDate,string SupplierId,PurchaseLineInput[] Lines);
public record SupplierPaymentInput(string DocNo,DateTime PaymentDate,string SupplierId,int? ReceiptId,decimal Amount);
public record AdvanceInput(string DocNo,DateTime PaymentDate,string CustomerId,decimal Amount,int VatRateId);
public record CustomerPaymentInput(string DocNo,DateTime PaymentDate,string CustomerId,int? SaleId,decimal Amount);
public record SaleInput(string DocNo,DateTime SaleDate,int OrderId);
public record VatInfo(int Id,string Code,string Title,decimal RatePercent,string Calculation,decimal Numerator,decimal Denominator);

public static class Accounting
{
    static decimal Money(decimal value)=>Math.Round(value,2,MidpointRounding.AwayFromZero);
    static string DocumentNo(string value)
    {
        string doc=value.Trim();
        if(doc.Length==0||doc.Length>40)throw new ArgumentException("Номер документа: от 1 до 40 символов.");
        return doc;
    }
    static void CheckDate(DateTime value)
    {
        if(value==default||value.Year<2000||value.Year>2100)throw new ArgumentException("Указать корректную дату документа.");
    }
    static void EnsureCounterparty(MySqlConnection c,string id,string kind)
    {
        var rows=Database.Rows(c,"SELECT kind FROM customers WHERE id=@id",("@id",id));
        if(rows.Count==0)throw new ArgumentException("Контрагент не найден: "+id);
        if(Convert.ToString(rows[0]["kind"])!=kind)throw new ArgumentException($"Для документа нужен контрагент вида «{kind}».");
    }
    public static VatInfo GetVatRate(MySqlConnection c,int id)
    {
        var rows=Database.Rows(c,"SELECT id,code,title,rate_percent,calculation,numerator,denominator FROM vat_rates WHERE id=@id",("@id",id));
        if(rows.Count==0)throw new ArgumentException("Ставка НДС не найдена: "+id);
        var r=rows[0];
        return new(Convert.ToInt32(r["id"]),(string)r["code"]!,(string)r["title"]!,Convert.ToDecimal(r["rate_percent"]),(string)r["calculation"]!,Convert.ToDecimal(r["numerator"]),Convert.ToDecimal(r["denominator"]));
    }
    public static (decimal Net,decimal Vat) SplitVat(decimal gross,string calculation,decimal numerator,decimal denominator)
    {
        gross=Money(gross);
        if(calculation=="exempt")return (gross,0m);
        if(calculation=="included")
        {
            if(denominator<=0)throw new ArgumentException("Некорректная расчётная ставка НДС.");
            decimal vat=Math.Round(gross*numerator/denominator,2,MidpointRounding.AwayFromZero);
            return (gross-vat,vat);
        }
        throw new ArgumentException("Цена указана с НДС. Выберите расчётную ставку, например 22/122.");
    }
    public static int CreatePurchaseReceipt(MySqlConnection c,PurchaseInput input,int? actorId=null)
    {
        string doc=DocumentNo(input.DocNo);CheckDate(input.DocDate);EnsureCounterparty(c,input.SupplierId,"Поставщик");
        if(input.Lines is null||input.Lines.Length==0)throw new ArgumentException("В поступлении должна быть хотя бы одна строка.");
        var lines=new List<(int MaterialId,decimal Quantity,decimal UnitPrice,int RateId,decimal Gross,decimal Net,decimal Vat)>();
        decimal totalGross=0,totalNet=0,totalVat=0;
        foreach(var l in input.Lines)
        {
            if(l.Quantity<=0)throw new ArgumentException("Количество материала должно быть положительным.");
            if(l.UnitPriceGross<0)throw new ArgumentException("Цена материала не может быть отрицательной.");
            var rate=GetVatRate(c,l.VatRateId);
            decimal gross=Money(l.Quantity*l.UnitPriceGross);
            var (net,vat)=SplitVat(gross,rate.Calculation,rate.Numerator,rate.Denominator);
            lines.Add((l.MaterialId,l.Quantity,l.UnitPriceGross,rate.Id,gross,net,vat));
            totalGross+=gross;totalNet+=net;totalVat+=vat;
        }
        using var tx=c.BeginTransaction();
        int receiptId;
        using(var cmd=Database.Cmd(c,"INSERT INTO purchase_receipts(doc_no,doc_date,supplier_id,total_net,total_vat,total_gross,created_by) VALUES(@d,@dt,@s,@n,@v,@g,@a)",
            ("@d",doc),("@dt",input.DocDate.Date),("@s",input.SupplierId),("@n",totalNet),("@v",totalVat),("@g",totalGross),("@a",actorId)))
        {
            cmd.ExecuteNonQuery();receiptId=checked((int)cmd.LastInsertedId);
        }
        int lineNo=1;
        foreach(var l in lines)
        {
            Database.Exec(c,"INSERT INTO purchase_receipt_lines(receipt_id,line_no,material_id,quantity,unit_price_gross,vat_rate_id,amount_gross,amount_net,vat_amount) VALUES(@r,@ln,@m,@q,@p,@v,@g,@n,@vat)",
                ("@r",receiptId),("@ln",lineNo++),("@m",l.MaterialId),("@q",l.Quantity),("@p",l.UnitPrice),("@v",l.RateId),("@g",l.Gross),("@n",l.Net),("@vat",l.Vat));
        }
        tx.Commit();return receiptId;
    }
    public static int PaySupplier(MySqlConnection c,SupplierPaymentInput input,int? actorId=null)
    {
        string doc=DocumentNo(input.DocNo);CheckDate(input.PaymentDate);EnsureCounterparty(c,input.SupplierId,"Поставщик");
        if(input.Amount<=0)throw new ArgumentException("Сумма оплаты должна быть положительной.");
        if(input.ReceiptId is int rid)
        {
            var rows=Database.Rows(c,"SELECT supplier_id,total_gross FROM purchase_receipts WHERE id=@id",("@id",rid));
            if(rows.Count==0)throw new ArgumentException("Поступление не найдено.");
            if(Convert.ToString(rows[0]["supplier_id"])!=input.SupplierId)throw new ArgumentException("Поступление относится к другому поставщику.");
            decimal paid=Convert.ToDecimal(Database.Rows(c,"SELECT COALESCE(SUM(amount),0) paid FROM supplier_payments WHERE receipt_id=@id",("@id",rid))[0]["paid"]);
            if(paid+input.Amount>Convert.ToDecimal(rows[0]["total_gross"]))throw new ArgumentException("Сумма оплаты превышает остаток по поступлению.");
        }
        using var cmd=Database.Cmd(c,"INSERT INTO supplier_payments(doc_no,payment_date,supplier_id,receipt_id,amount,created_by) VALUES(@d,@dt,@s,@r,@a,@u)",
            ("@d",doc),("@dt",input.PaymentDate.Date),("@s",input.SupplierId),("@r",input.ReceiptId),("@a",input.Amount),("@u",actorId));
        cmd.ExecuteNonQuery();return checked((int)cmd.LastInsertedId);
    }
    public static int AddCustomerAdvance(MySqlConnection c,AdvanceInput input,int? actorId=null)
    {
        string doc=DocumentNo(input.DocNo);CheckDate(input.PaymentDate);EnsureCounterparty(c,input.CustomerId,"Покупатель");
        if(input.Amount<=0)throw new ArgumentException("Сумма аванса должна быть положительной.");
        var rate=GetVatRate(c,input.VatRateId);
        decimal vat=SplitVat(input.Amount,rate.Calculation,rate.Numerator,rate.Denominator).Vat;
        using var cmd=Database.Cmd(c,"INSERT INTO customer_payments(doc_no,payment_date,customer_id,kind,sale_id,amount,vat_rate_id,vat_amount,created_by) VALUES(@d,@dt,@c,'Аванс',NULL,@a,@v,@vat,@u)",
            ("@d",doc),("@dt",input.PaymentDate.Date),("@c",input.CustomerId),("@a",input.Amount),("@v",rate.Id),("@vat",vat),("@u",actorId));
        cmd.ExecuteNonQuery();return checked((int)cmd.LastInsertedId);
    }
    public static int AddCustomerPayment(MySqlConnection c,CustomerPaymentInput input,int? actorId=null)
    {
        string doc=DocumentNo(input.DocNo);CheckDate(input.PaymentDate);EnsureCounterparty(c,input.CustomerId,"Покупатель");
        if(input.Amount<=0)throw new ArgumentException("Сумма оплаты должна быть положительной.");
        if(input.SaleId is int sid)
        {
            var rows=Database.Rows(c,"SELECT customer_id,outstanding FROM v_sales_receivables WHERE id=@id",("@id",sid));
            if(rows.Count==0)throw new ArgumentException("Реализация не найдена.");
            if(Convert.ToString(rows[0]["customer_id"])!=input.CustomerId)throw new ArgumentException("Реализация относится к другому покупателю.");
            if(input.Amount>Convert.ToDecimal(rows[0]["outstanding"]))throw new ArgumentException("Сумма оплаты превышает остаток по реализации.");
        }
        using var cmd=Database.Cmd(c,"INSERT INTO customer_payments(doc_no,payment_date,customer_id,kind,sale_id,amount,vat_rate_id,vat_amount,created_by) VALUES(@d,@dt,@c,'Оплата',@s,@a,NULL,0,@u)",
            ("@d",doc),("@dt",input.PaymentDate.Date),("@c",input.CustomerId),("@s",input.SaleId),("@a",input.Amount),("@u",actorId));
        cmd.ExecuteNonQuery();return checked((int)cmd.LastInsertedId);
    }
    public static void SetOrderDiscount(MySqlConnection c,int orderId,decimal discountPercent)
    {
        if(discountPercent<0||discountPercent>100)throw new ArgumentException("Скидка должна быть от 0 до 100 процентов.");
        if(Database.Rows(c,"SELECT id FROM orders WHERE id=@id",("@id",orderId)).Count==0)throw new ArgumentException("Заказ не найден.");
        Database.Exec(c,"INSERT INTO order_discounts(order_id,discount_percent) VALUES(@o,@d) ON DUPLICATE KEY UPDATE discount_percent=@d",("@o",orderId),("@d",discountPercent));
    }
    public static int CreateSaleFromOrder(MySqlConnection c,SaleInput input,int? actorId=null)
    {
        string doc=DocumentNo(input.DocNo);CheckDate(input.SaleDate);
        using var tx=c.BeginTransaction();
        var order=Database.Rows(c,"SELECT customer_id,status FROM orders WHERE id=@id FOR UPDATE",("@id",input.OrderId));
        if(order.Count==0)throw new ArgumentException("Заказ не найден.");
        EnsureCounterparty(c,(string)order[0]["customer_id"]!,"Покупатель");
        if(Database.Rows(c,"SELECT id FROM sales WHERE order_id=@id",("@id",input.OrderId)).Count>0)throw new ArgumentException("По заказу уже оформлена реализация.");
        var orderLines=Database.Rows(c,"SELECT product_id,quantity FROM order_lines WHERE order_id=@id ORDER BY product_id",("@id",input.OrderId));
        if(orderLines.Count==0)throw new ArgumentException("В заказе нет строк.");
        var discountRows=Database.Rows(c,"SELECT discount_percent FROM order_discounts WHERE order_id=@id",("@id",input.OrderId));
        decimal discount=discountRows.Count==0?0:Convert.ToDecimal(discountRows[0]["discount_percent"]);
        var lines=new List<(int ProductId,int Qty,decimal ListPrice,decimal Gross,decimal Net,decimal Vat,int RateId)>();
        decimal totalGross=0,totalNet=0,totalVat=0;
        foreach(var ol in orderLines)
        {
            int productId=Convert.ToInt32(ol["product_id"]),qty=Convert.ToInt32(ol["quantity"]);
            var priceRows=Database.Rows(c,"SELECT price_gross,vat_rate_id FROM product_prices WHERE product_id=@p AND valid_from<=@d ORDER BY valid_from DESC LIMIT 1",("@p",productId),("@d",input.SaleDate.Date));
            if(priceRows.Count==0)throw new ArgumentException("Для изделия не задана цена на дату реализации: "+productId);
            decimal listPrice=Convert.ToDecimal(priceRows[0]["price_gross"]);int rateId=Convert.ToInt32(priceRows[0]["vat_rate_id"]);
            var rate=GetVatRate(c,rateId);
            decimal gross=Money(qty*listPrice*(1m-discount/100m));
            var (net,vat)=SplitVat(gross,rate.Calculation,rate.Numerator,rate.Denominator);
            lines.Add((productId,qty,listPrice,gross,net,vat,rate.Id));totalGross+=gross;totalNet+=net;totalVat+=vat;
        }
        int saleId;
        using(var cmd=Database.Cmd(c,"INSERT INTO sales(doc_no,sale_date,order_id,customer_id,discount_percent,total_net,total_vat,total_gross,created_by) VALUES(@d,@dt,@o,@c,@disc,@n,@v,@g,@u)",
            ("@d",doc),("@dt",input.SaleDate.Date),("@o",input.OrderId),("@c",(string)order[0]["customer_id"]!),("@disc",discount),("@n",totalNet),("@v",totalVat),("@g",totalGross),("@u",actorId)))
        {
            cmd.ExecuteNonQuery();saleId=checked((int)cmd.LastInsertedId);
        }
        int lineNo=1;
        foreach(var l in lines)
            Database.Exec(c,"INSERT INTO sales_lines(sale_id,line_no,product_id,quantity,list_price_gross,discount_percent,vat_rate_id,amount_gross,amount_net,vat_amount) VALUES(@s,@ln,@p,@q,@lp,@d,@v,@g,@n,@vat)",
                ("@s",saleId),("@ln",lineNo++),("@p",l.ProductId),("@q",l.Qty),("@lp",l.ListPrice),("@d",discount),("@v",l.RateId),("@g",l.Gross),("@n",l.Net),("@vat",l.Vat));
        decimal remaining=totalGross;
        var payments=Database.Rows(c,"SELECT id,amount,vat_rate_id,vat_amount FROM customer_payments WHERE customer_id=@c AND kind='Аванс' ORDER BY payment_date,id FOR UPDATE",("@c",(string)order[0]["customer_id"]!));
        foreach(var pay in payments)
        {
            if(remaining<=0)break;
            int paymentId=Convert.ToInt32(pay["id"]);decimal paid=Convert.ToDecimal(pay["amount"]);decimal paidVat=Convert.ToDecimal(pay["vat_amount"]);
            var used=Database.Rows(c,"SELECT COALESCE(SUM(amount),0) applied,COALESCE(SUM(vat_amount),0) vat_applied FROM advance_applications WHERE payment_id=@id",("@id",paymentId))[0];
            decimal applied=Convert.ToDecimal(used["applied"]),appliedVat=Convert.ToDecimal(used["vat_applied"]);
            decimal available=paid-applied;if(available<=0)continue;
            decimal take=Math.Min(available,remaining);
            decimal takeVat;
            if(take==available)takeVat=Math.Max(0m,paidVat-appliedVat);
            else
            {
                var rate=GetVatRate(c,Convert.ToInt32(pay["vat_rate_id"]));
                takeVat=Math.Min(Math.Max(0m,paidVat-appliedVat),Math.Round(take*rate.Numerator/rate.Denominator,2,MidpointRounding.AwayFromZero));
            }
            Database.Exec(c,"INSERT INTO advance_applications(payment_id,sale_id,amount,vat_amount) VALUES(@p,@s,@a,@v)",("@p",paymentId),("@s",saleId),("@a",take),("@v",takeVat));
            remaining-=take;
        }
        tx.Commit();return saleId;
    }
    public static void WriteOffOrderMaterials(MySqlConnection c,int orderId,DateTime date,int? actorId=null)
    {
        CheckDate(date);
        if(Database.Rows(c,"SELECT id FROM orders WHERE id=@id",("@id",orderId)).Count==0)throw new ArgumentException("Заказ не найден.");
        using var tx=c.BeginTransaction();
        var reqs=Database.Rows(c,"SELECT n.material_id,m.name,SUM(l.quantity*n.norm) required_qty FROM order_lines l JOIN material_norms n ON n.product_id=l.product_id JOIN materials m ON m.id=n.material_id WHERE l.order_id=@id GROUP BY n.material_id,m.name ORDER BY n.material_id",("@id",orderId));
        var writtenRows=Database.Rows(c,"SELECT l.material_id,COALESCE(SUM(w.quantity),0) written FROM material_writeoffs w JOIN purchase_receipt_lines l ON l.id=w.receipt_line_id WHERE w.order_id=@id GROUP BY l.material_id",("@id",orderId));
        var written=writtenRows.ToDictionary(r=>Convert.ToInt32(r["material_id"]),r=>Convert.ToDecimal(r["written"]));
        foreach(var req in reqs)
        {
            int materialId=Convert.ToInt32(req["material_id"]);string materialName=(string)req["name"]!;
            decimal veryNeed=Convert.ToDecimal(req["required_qty"])-(written.TryGetValue(materialId,out var already)?already:0m);
            if(veryNeed<=0)continue;
            decimal need=veryNeed;
            var receiptLines=Database.Rows(c,"SELECT l.id,l.quantity,l.unit_price_gross,l.amount_gross,l.amount_net,l.vat_amount,l.vat_rate_id,COALESCE((SELECT SUM(w.quantity) FROM material_writeoffs w WHERE w.receipt_line_id=l.id),0) used_qty,COALESCE((SELECT SUM(w.amount_gross) FROM material_writeoffs w WHERE w.receipt_line_id=l.id),0) used_gross,COALESCE((SELECT SUM(w.amount_net) FROM material_writeoffs w WHERE w.receipt_line_id=l.id),0) used_net,COALESCE((SELECT SUM(w.vat_amount) FROM material_writeoffs w WHERE w.receipt_line_id=l.id),0) used_vat FROM purchase_receipt_lines l JOIN purchase_receipts r ON r.id=l.receipt_id WHERE l.material_id=@m ORDER BY r.doc_date,r.id,l.line_no",("@m",materialId));
            foreach(var rl in receiptLines)
            {
                if(need<=0)break;
                decimal available=Convert.ToDecimal(rl["quantity"])-Convert.ToDecimal(rl["used_qty"]);
                if(available<=0)continue;
                decimal take=Math.Min(available,need);
                decimal lineGross=Convert.ToDecimal(rl["amount_gross"])-Convert.ToDecimal(rl["used_gross"]);
                decimal lineNet=Convert.ToDecimal(rl["amount_net"])-Convert.ToDecimal(rl["used_net"]);
                decimal lineVat=Convert.ToDecimal(rl["vat_amount"])-Convert.ToDecimal(rl["used_vat"]);
                decimal gross,net,vat;
                if(take==available){gross=lineGross;net=lineNet;vat=lineVat;}
                else
                {
                    gross=Money(take*Convert.ToDecimal(rl["unit_price_gross"]));
                    var rate=GetVatRate(c,Convert.ToInt32(rl["vat_rate_id"]));
                    (net,vat)=SplitVat(gross,rate.Calculation,rate.Numerator,rate.Denominator);
                }
                Database.Exec(c,"INSERT INTO material_writeoffs(order_id,receipt_line_id,quantity,writeoff_date,amount_gross,amount_net,vat_amount,created_by) VALUES(@o,@l,@q,@d,@g,@n,@v,@u)",("@o",orderId),("@l",Convert.ToInt32(rl["id"])),("@q",take),("@d",date.Date),("@g",gross),("@n",net),("@v",vat),("@u",actorId));
                need-=take;
            }
            if(need>0)throw new InvalidOperationException($"Недостаточно поступившего материала «{materialName}» для списания на заказ №{orderId}.");
        }
        tx.Commit();
    }
    public static void RunDemo(MySqlConnection c)
    {
        var existing=Database.Rows(c,"SELECT id FROM purchase_receipts WHERE doc_no='ПОСТ-ДЕМО-11'");
        if(existing.Count>0){Console.WriteLine("Демонстрационные документы уже созданы.");return;}
        int admin=Convert.ToInt32(Database.Rows(c,"SELECT id FROM users WHERE login='admin' LIMIT 1")[0]["id"]);
        DateTime today=DateTime.Today;
        var order=Database.Rows(c,"CALL sp_create_order(@c,@a,@p,@q)",("@c","000000002"),("@a",admin),("@p",1),("@q",4));
        int orderId=Convert.ToInt32(order[0]["id"]);
        Database.Exec(c,"CALL sp_change_status(@id,@s)",("@id",orderId),("@s","В производстве"));
        int receiptId=CreatePurchaseReceipt(c,new("ПОСТ-ДЕМО-11",today,"000000001",new[]{
            new PurchaseLineInput(1,0.092m,606m,10),new PurchaseLineInput(2,8m,117m,10),new PurchaseLineInput(3,16m,173m,10),new PurchaseLineInput(4,16m,289m,10),new PurchaseLineInput(5,4m,3305m,10)}),admin);
        decimal receiptTotal=Convert.ToDecimal(Database.Rows(c,"SELECT total_gross FROM purchase_receipts WHERE id=@id",("@id",receiptId))[0]["total_gross"]);
        PaySupplier(c,new("ОПЛ-ДЕМО-11",today,"000000001",receiptId,receiptTotal),admin);
        AddCustomerAdvance(c,new("АВ-ДЕМО-11",today,"000000002",30000m,10),admin);
        SetOrderDiscount(c,orderId,10m);
        int saleId=CreateSaleFromOrder(c,new("РЕАЛ-ДЕМО-11",today,orderId),admin);
        WriteOffOrderMaterials(c,orderId,today,admin);
        AddCustomerPayment(c,new("ОПЛ-ПОК-ДЕМО-11",today,"000000002",saleId,24000m),admin);
        Console.WriteLine($"Демо создано: заказ №{orderId}, поступление №{receiptId}, реализация №{saleId}.");
    }
    public static Dictionary<string,object?> Overview(MySqlConnection c)
    {
        return new()
        {
            ["organization"]=Database.Rows(c,"SELECT o.id,o.name,o.inn,o.address,o.responsible_person,lf.name legal_form,o.opening_cash_balance,(SELECT ts.name FROM organization_tax_systems h JOIN tax_systems ts ON ts.id=h.tax_system_id WHERE h.organization_id=o.id AND h.effective_from<=CURDATE() AND (h.effective_to IS NULL OR h.effective_to>=CURDATE()) ORDER BY h.effective_from DESC LIMIT 1) tax_system FROM organizations o JOIN legal_forms lf ON lf.id=o.legal_form_id WHERE o.is_own=TRUE LIMIT 1"),
            ["contacts"]=Database.Rows(c,"SELECT oc.id,ct.name type,oc.value,oc.is_primary FROM organization_contacts oc JOIN contact_types ct ON ct.id=oc.contact_type_id ORDER BY oc.id"),
            ["tax_history"]=Database.Rows(c,"SELECT h.id,ts.name tax_system,h.effective_from,h.effective_to FROM organization_tax_systems h JOIN tax_systems ts ON ts.id=h.tax_system_id ORDER BY h.effective_from"),
            ["vat_rates"]=Database.Rows(c,"SELECT id,code,title,rate_percent,calculation,numerator,denominator FROM vat_rates ORDER BY id"),
            ["purchases"]=Database.Rows(c,"SELECT * FROM v_purchase_receipts ORDER BY id DESC"),
            ["purchase_lines"]=Database.Rows(c,"SELECT l.id,l.receipt_id,m.name material,l.quantity,l.unit_price_gross,l.amount_net,l.vat_amount,l.amount_gross,v.title vat_rate FROM purchase_receipt_lines l JOIN materials m ON m.id=l.material_id JOIN vat_rates v ON v.id=l.vat_rate_id ORDER BY l.id"),
            ["supplier_payments"]=Database.Rows(c,"SELECT p.id,p.doc_no,p.payment_date,c.name supplier,p.amount,p.receipt_id FROM supplier_payments p JOIN customers c ON c.id=p.supplier_id ORDER BY p.id DESC"),
            ["sales"]=Database.Rows(c,"SELECT * FROM v_sales_receivables ORDER BY id DESC"),
            ["sales_lines"]=Database.Rows(c,"SELECT l.id,l.sale_id,p.name product,l.quantity,l.list_price_gross,l.discount_percent,l.amount_net,l.vat_amount,l.amount_gross,v.title vat_rate FROM sales_lines l JOIN products p ON p.id=l.product_id JOIN vat_rates v ON v.id=l.vat_rate_id ORDER BY l.id"),
            ["customer_payments"]=Database.Rows(c,"SELECT p.id,p.doc_no,p.payment_date,c.name customer,p.kind,p.sale_id,p.amount,p.vat_amount FROM customer_payments p JOIN customers c ON c.id=p.customer_id ORDER BY p.id DESC"),
            ["advances"]=Database.Rows(c,"SELECT * FROM v_customer_advances ORDER BY payment_id DESC"),
            ["writeoffs"]=Database.Rows(c,"SELECT w.id,w.order_id,m.name material,w.quantity,w.amount_net,w.vat_amount,w.amount_gross,w.writeoff_date FROM material_writeoffs w JOIN purchase_receipt_lines l ON l.id=w.receipt_line_id JOIN materials m ON m.id=l.material_id ORDER BY w.id"),
            ["order_input_vat"]=Database.Rows(c,"SELECT * FROM v_order_input_vat WHERE input_vat_deductible>0 ORDER BY order_id"),
            ["revenue"]=Database.Rows(c,"SELECT * FROM v_revenue"),
            ["vat"]=Database.Rows(c,"SELECT * FROM v_vat_summary"),
            ["cash"]=Database.Rows(c,"SELECT * FROM v_cash_balance")
        };
    }
}
