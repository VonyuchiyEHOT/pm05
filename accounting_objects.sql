CREATE OR REPLACE VIEW v_purchase_receipts AS
SELECT r.id,r.doc_no,r.doc_date,r.supplier_id,c.name supplier_name,r.total_net,r.total_vat,r.total_gross,COALESCE(p.paid,0) paid_amount,r.total_gross-COALESCE(p.paid,0) outstanding
FROM purchase_receipts r
JOIN customers c ON c.id=r.supplier_id
LEFT JOIN (SELECT receipt_id,SUM(amount) paid FROM supplier_payments WHERE receipt_id IS NOT NULL GROUP BY receipt_id) p ON p.receipt_id=r.id;

CREATE OR REPLACE VIEW v_sales_receivables AS
SELECT s.id,s.doc_no,s.sale_date,s.order_id,s.customer_id,c.name customer_name,s.discount_percent,s.total_net,s.total_vat,s.total_gross,
 COALESCE(a.applied,0) advance_applied,COALESCE(p.paid,0) paid_after,COALESCE(a.applied,0)+COALESCE(p.paid,0) paid_total,
 s.total_gross-COALESCE(a.applied,0)-COALESCE(p.paid,0) outstanding
FROM sales s
JOIN customers c ON c.id=s.customer_id
LEFT JOIN (SELECT sale_id,SUM(amount) applied FROM advance_applications GROUP BY sale_id) a ON a.sale_id=s.id
LEFT JOIN (SELECT sale_id,SUM(amount) paid FROM customer_payments WHERE kind='Оплата' AND sale_id IS NOT NULL GROUP BY sale_id) p ON p.sale_id=s.id;

CREATE OR REPLACE VIEW v_customer_advances AS
SELECT p.id payment_id,p.doc_no,p.payment_date,p.customer_id,c.name customer_name,p.amount,p.vat_rate_id,v.title vat_rate,p.vat_amount,
 COALESCE(a.applied,0) applied_amount,COALESCE(a.vat_applied,0) vat_applied,
 p.amount-COALESCE(a.applied,0) unapplied_amount,p.vat_amount-COALESCE(a.vat_applied,0) vat_remaining
FROM customer_payments p
JOIN customers c ON c.id=p.customer_id
LEFT JOIN vat_rates v ON v.id=p.vat_rate_id
LEFT JOIN (SELECT payment_id,SUM(amount) applied,SUM(vat_amount) vat_applied FROM advance_applications GROUP BY payment_id) a ON a.payment_id=p.id
WHERE p.kind='Аванс';

CREATE OR REPLACE VIEW v_order_material_requirements AS
SELECT o.id order_id,n.material_id,m.name material_name,m.unit,SUM(l.quantity*n.norm) required_qty
FROM orders o
JOIN order_lines l ON l.order_id=o.id
JOIN material_norms n ON n.product_id=l.product_id
JOIN materials m ON m.id=n.material_id
GROUP BY o.id,n.material_id,m.name,m.unit;

CREATE OR REPLACE VIEW v_order_material_writeoffs AS
SELECT w.order_id,l.material_id,SUM(w.quantity) written_qty,SUM(w.amount_gross) amount_gross,SUM(w.amount_net) amount_net,SUM(w.vat_amount) vat_amount
FROM material_writeoffs w
JOIN purchase_receipt_lines l ON l.id=w.receipt_line_id
GROUP BY w.order_id,l.material_id;

CREATE OR REPLACE VIEW v_order_input_vat AS
SELECT o.id order_id,COALESCE(SUM(w.amount_net),0) written_off_net,COALESCE(SUM(w.vat_amount),0) input_vat_deductible,COALESCE(SUM(w.amount_gross),0) written_off_gross
FROM orders o
LEFT JOIN material_writeoffs w ON w.order_id=o.id
GROUP BY o.id;

CREATE OR REPLACE VIEW v_revenue AS
SELECT COALESCE(SUM(total_net),0) revenue_net,COALESCE(SUM(total_vat),0) vat_on_sales,COALESCE(SUM(total_gross),0) revenue_gross FROM sales;

CREATE OR REPLACE VIEW v_vat_summary AS
SELECT x.output_sales_vat,x.output_advance_vat,x.output_vat_total,x.input_material_vat,x.advance_vat_recovered,x.input_vat_total,
 x.output_vat_total-x.input_vat_total vat_balance,
 CASE WHEN x.output_vat_total>=x.input_vat_total THEN x.output_vat_total-x.input_vat_total ELSE 0 END vat_to_pay,
 CASE WHEN x.input_vat_total>x.output_vat_total THEN x.input_vat_total-x.output_vat_total ELSE 0 END vat_to_refund
FROM (
 SELECT
  (SELECT COALESCE(SUM(total_vat),0) FROM sales) output_sales_vat,
  (SELECT COALESCE(SUM(vat_amount),0) FROM customer_payments WHERE kind='Аванс') output_advance_vat,
  (SELECT COALESCE(SUM(total_vat),0) FROM sales)+(SELECT COALESCE(SUM(vat_amount),0) FROM customer_payments WHERE kind='Аванс') output_vat_total,
  (SELECT COALESCE(SUM(vat_amount),0) FROM material_writeoffs) input_material_vat,
  (SELECT COALESCE(SUM(vat_amount),0) FROM advance_applications) advance_vat_recovered,
  (SELECT COALESCE(SUM(vat_amount),0) FROM material_writeoffs)+(SELECT COALESCE(SUM(vat_amount),0) FROM advance_applications) input_vat_total
) x;

CREATE OR REPLACE VIEW v_cash_balance AS
SELECT o.id organization_id,o.name,o.opening_cash_balance,
 (SELECT COALESCE(SUM(amount),0) FROM customer_payments) customer_receipts,
 (SELECT COALESCE(SUM(amount),0) FROM supplier_payments) supplier_payments,
 o.opening_cash_balance+(SELECT COALESCE(SUM(amount),0) FROM customer_payments)-(SELECT COALESCE(SUM(amount),0) FROM supplier_payments) cash_balance
FROM organizations o
WHERE o.is_own=TRUE;
