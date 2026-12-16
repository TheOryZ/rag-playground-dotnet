"""Generates the two synthetic Office-style sample documents of the Kestrel Haul dataset:

  data/kestrel-haul/operations/depot-facilities-guide.docx   (Word: headings, bullet list, table, header/footer)
  data/kestrel-haul/customer/parcel-locker-guide.pdf         (PDF: headings, two tables, running header, page numbers, 2 pages)

All content is invented. Needs:  pip install python-docx reportlab
Run from the repository root:    python tools/generate-sample-documents.py
(The files are produced by python-docx and reportlab, not saved by Microsoft Word or Acrobat.)
"""
from pathlib import Path

from docx import Document
from reportlab.lib import colors
from reportlab.lib.pagesizes import A4
from reportlab.lib.styles import getSampleStyleSheet
from reportlab.platypus import PageBreak, Paragraph, SimpleDocTemplate, Spacer, Table, TableStyle

ROOT = Path(__file__).resolve().parent.parent / "data" / "kestrel-haul"


def make_word() -> None:
    doc = Document()
    doc.core_properties.author = "Synthetic sample data"
    doc.core_properties.title = "Depot Facilities Guide"
    doc.sections[0].header.paragraphs[0].text = "Kestrel Haul - internal use"
    doc.sections[0].footer.paragraphs[0].text = "Depot Facilities Guide - maintained by Facilities Management"

    doc.add_heading("Depot Facilities Guide", 0)
    doc.add_paragraph("This guide describes the shared facilities of the Kestrel Haul depots for staff and visitors.")

    doc.add_heading("Cafeteria", 1)
    doc.add_paragraph("The depot cafeteria opens at 07:45 on weekdays and closes at 15:30. Hot meals are served until 14:00. "
                      "Vending machines in the lobby are available around the clock for all depot staff.")

    doc.add_heading("Visitor parking", 1)
    doc.add_paragraph("Visitors must register at the gate before parking. The maximum stay depends on the parking zone, "
                      "as listed in the table below. Vehicles that exceed the maximum stay are reported to the gate office on the same day.")
    table = doc.add_table(rows=1, cols=2)
    table.style = "Table Grid"
    table.rows[0].cells[0].text, table.rows[0].cells[1].text = "Zone", "Maximum stay"
    for zone, stay in [("A", "2 hours"), ("B", "4 hours"), ("C", "8 hours")]:
        cells = table.add_row().cells
        cells[0].text, cells[1].text = zone, stay

    doc.add_heading("Lost property", 1)
    doc.add_paragraph("If you lose or find an item on depot premises, follow these steps:")
    for step in ["Report the item at the gate office.", "Describe the item and where it was lost.",
                 "Collect the item within 30 days; unclaimed items are donated after that."]:
        doc.add_paragraph(step, style="List Bullet")

    target = ROOT / "operations" / "depot-facilities-guide.docx"
    doc.save(target)
    print("wrote", target.relative_to(ROOT.parent.parent))


def make_pdf() -> None:
    styles = getSampleStyleSheet()
    grid = TableStyle([("GRID", (0, 0), (-1, -1), 0.5, colors.grey), ("BACKGROUND", (0, 0), (-1, 0), colors.lightgrey),
                       ("LEFTPADDING", (0, 0), (-1, -1), 6), ("RIGHTPADDING", (0, 0), (-1, -1), 6)])

    def decorate(canvas, doc):
        canvas.saveState()
        canvas.setFont("Helvetica", 9)
        canvas.drawString(60, 810, "Kestrel Haul - customer information")
        canvas.drawCentredString(297, 30, f"Page {doc.page}")
        canvas.restoreState()

    story = [
        Paragraph("Parcel Locker Guide", styles["Title"]),
        Paragraph("Parcel lockers let customers collect a parcel at any time, without waiting for a delivery slot.", styles["BodyText"]),
        Paragraph("Locker sizes", styles["Heading1"]),
        Paragraph("Each parcel is assigned to the smallest locker that fits it. The maximum weight and dimensions per size are listed below.", styles["BodyText"]),
        Table([["Size", "Maximum weight", "Maximum dimensions"],
               ["Small", "3 kg", "35 x 25 x 10 cm"],
               ["Medium", "10 kg", "40 x 30 x 20 cm"],
               ["Large", "20 kg", "60 x 40 x 40 cm"]], style=grid),
        Spacer(1, 12),
        Paragraph("How to collect a parcel", styles["Heading1"]),
        Paragraph("When the parcel is placed in the locker, the customer receives a message with a collection code. "
                  "Enter the code on the locker screen and the door opens.", styles["BodyText"]),
        PageBreak(),
        Paragraph("Collection code and storage", styles["Heading1"]),
        Paragraph("The collection code is valid for 48 hours after the parcel is placed in the locker. "
                  "After that the code expires and the parcel is taken out and returned to the depot. "
                  "A new code can be requested once through the customer portal, which restarts the 48 hours.", styles["BodyText"]),
        Paragraph("Lockers and returns", styles["Heading1"]),
        Paragraph("Customers can also use a locker to return a parcel. The return label must be printed or shown as a code on the locker screen. "
                  "Returns left in a locker are collected on the next working day.", styles["BodyText"]),
    ]
    target = ROOT / "customer" / "parcel-locker-guide.pdf"
    SimpleDocTemplate(str(target), pagesize=A4, title="Parcel Locker Guide", author="Synthetic sample data").build(
        story, onFirstPage=decorate, onLaterPages=decorate)
    print("wrote", target.relative_to(ROOT.parent.parent))


if __name__ == "__main__":
    make_word()
    make_pdf()
