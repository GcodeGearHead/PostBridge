# How to Use PostBridge — Print Tickets, Notes & To-Do Lists

![PostBridge Windows ticket designer showing a 58 mm receipt preview and POS-58 print controls](images/postbridge-v2-thermal-printer-designer.png)

[Back to README and installation](README.md#installation)

## 1. Connect your printer

Turn on the printer, connect its USB cable, and load thermal paper. The printer should already work from a normal Windows application before you use PostBridge.

Open **Printers** in the sidebar. Your printer should appear in the list. Click **Refresh** if you have just connected it.

For a POS-58 connected through its Windows driver, keep the native driver. **Install WebUSB** changes how the device is accessed and is not needed for this workflow.

## 2. Create or choose a ticket

Open **Ticket designer**.

| Control | What it does |
| --- | --- |
| Template | Switch between saved ticket designs. |
| New | Create another ticket template. |
| Rename | Give the current template a useful name. |
| Duplicate | Copy a design so you can make a variation. |
| Delete | Remove the selected template. |
| Paper size | Choose the width of your thermal roll: use **58 mm** for a POS-58. |
| Font | Choose the ticket typeface. |

Design changes are saved automatically. Use **Duplicate** before experimenting with a design you want to keep.

## 3. Add and edit content

Click a tool on the left, then edit its block in the **Layout Editor**.

| Tool | Use it for |
| --- | --- |
| Add Text | Titles, messages, shopping lists, or tasks. |
| Add QR | A scannable link or short text. |
| Add Barcode | A barcode value and format. |
| Add Logo | An image from your computer. |
| Add Separator | A horizontal dividing line. |
| Space | Blank lines between sections. |
| Columns | Content arranged beside other content. |
| Dynamic table | Repeated rows supplied through an array variable. |

Use the arrow buttons to reorder blocks and the bin button to remove a block. Expand a block to see its editing controls. Text blocks support alignment, bold text, and size changes.

**Live Preview** on the right updates as you edit. Click a preview element to select its corresponding block. Thermal printing is monochrome, so simple, high-contrast logos generally reproduce more clearly than detailed colour artwork.

### Example: a simple to-do list

1. Create a new template named **Today's tasks**.
2. Choose **58 mm** paper.
3. Add a bold, centred title: `TO DO TODAY`.
4. Add a separator.
5. Add a text block such as:

```text
[ ] Buy milk
[ ] Clear the workbench
[ ] Finish one small project
```

6. Add a little space at the bottom and check the preview.

## 4. Print the current design

Above **Live Preview**:

1. Choose your printer in the **Printer** dropdown. PostBridge defaults to **POS-58** when it finds that exact name.
2. Check the paper size at the top of the editor.
3. Click **Print ticket** once.
4. Wait for the message beneath the button.

The button is disabled while the job is being sent. **Ticket sent to POS-58.** means submission succeeded. Confirm that the paper came out and that the layout looks right.

The button prints the current design with its selected paper width, typeface, and default variable values. To change the printed message, edit a block and print again.

## 5. Reuse designs and variables

Use the **Template** dropdown to return to a saved design. For occasional notes, keep a simple template and replace its text each time.

Variables are useful for information that changes, such as a date or customer name. Add variables in the designer, assign default values, and insert the corresponding token into a block. Default values are used when printing from the designer. System variables supply values such as the current date and time.

For dynamic tables and externally supplied values, use the connector's documented request format. You can start with ordinary text and images without setting up any integration.

## 6. Optional: print from another program

The **Connector** page shows the local server address and API examples. Keep PostBridge running while another program sends print requests. See the [README API example](README.md#local-http-print-api) for a PowerShell request.

The **Requests** page helps you inspect incoming connector activity. Keep the connector local unless you specifically need and understand network access.

## If something goes wrong

- **No printer in the dropdown:** open **Printers**, click **Refresh**, and return to the designer.
- **No paper despite a success message:** inspect the Windows print queue, power, roll orientation, and printer lights.
- **Clipped output:** use 58 mm in the designer for the POS-58 and check Windows printer preferences.
- **Faint or blank output:** check which side of the thermal paper faces the print head.
- **Unexpected layout:** simplify the ticket to one short text block, then add other elements back gradually.
- **Print error:** read the status message below **Print ticket** and confirm the printer works from another Windows app.

Your desktop shortcut opens the working app folder. Keep that folder intact. Ticket templates and settings are stored separately in the app's local user data, so keep that data when moving or updating the app.