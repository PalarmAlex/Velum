using System;
using System.Drawing;
using System.Windows.Forms;

namespace Velum.UI.DocumentTemplates
{
  partial class VelumTemplateSettingsForm
  {
    private System.ComponentModel.IContainer components = null;

    protected override void Dispose(bool disposing)
    {
      if (disposing && (components != null))
        components.Dispose();
      base.Dispose(disposing);
    }

    #region Windows Form Designer generated code

    private void InitializeComponent()
    {
            System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(VelumTemplateSettingsForm));
            this._rootLayout = new System.Windows.Forms.TableLayoutPanel();
            this._gridPanel = new System.Windows.Forms.Panel();
            this._paramsGrid = new System.Windows.Forms.DataGridView();
            this.colCode = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.colMeaning = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.colNote = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this._statusLabel = new System.Windows.Forms.Label();
            this._btnRow = new System.Windows.Forms.TableLayoutPanel();
            this._editButtonsPanel = new System.Windows.Forms.FlowLayoutPanel();
            this._btnClose = new System.Windows.Forms.Button();
            this._rootLayout.SuspendLayout();
            this._gridPanel.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this._paramsGrid)).BeginInit();
            this._btnRow.SuspendLayout();
            this._editButtonsPanel.SuspendLayout();
            this.SuspendLayout();
            // 
            // _rootLayout
            // 
            this._rootLayout.ColumnCount = 1;
            this._rootLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._rootLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 20F));
            this._rootLayout.Controls.Add(this._gridPanel, 0, 0);
            this._rootLayout.Controls.Add(this._btnRow, 0, 1);
            this._rootLayout.Dock = System.Windows.Forms.DockStyle.Fill;
            this._rootLayout.Location = new System.Drawing.Point(0, 0);
            this._rootLayout.Name = "_rootLayout";
            this._rootLayout.Padding = new System.Windows.Forms.Padding(10);
            this._rootLayout.RowCount = 2;
            this._rootLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this._rootLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 42F));
            this._rootLayout.Size = new System.Drawing.Size(620, 420);
            this._rootLayout.TabIndex = 0;
            // 
            // _gridPanel
            // 
            this._gridPanel.Controls.Add(this._paramsGrid);
            this._gridPanel.Controls.Add(this._statusLabel);
            this._gridPanel.Dock = System.Windows.Forms.DockStyle.Fill;
            this._gridPanel.Location = new System.Drawing.Point(13, 13);
            this._gridPanel.Name = "_gridPanel";
            this._gridPanel.Size = new System.Drawing.Size(594, 352);
            this._gridPanel.TabIndex = 0;
            // 
            // _paramsGrid
            // 
            this._paramsGrid.AllowUserToAddRows = false;
            this._paramsGrid.AllowUserToDeleteRows = false;
            this._paramsGrid.AllowUserToResizeRows = false;
            this._paramsGrid.AutoSizeColumnsMode = System.Windows.Forms.DataGridViewAutoSizeColumnsMode.AllCells;
            this._paramsGrid.AutoSizeRowsMode = System.Windows.Forms.DataGridViewAutoSizeRowsMode.AllCells;
            this._paramsGrid.ColumnHeadersHeightSizeMode = System.Windows.Forms.DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            this._paramsGrid.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] {
            this.colCode,
            this.colMeaning,
            this.colNote});
            this._paramsGrid.Dock = System.Windows.Forms.DockStyle.Fill;
            this._paramsGrid.Location = new System.Drawing.Point(0, 0);
            this._paramsGrid.MultiSelect = false;
            this._paramsGrid.Name = "_paramsGrid";
            this._paramsGrid.ReadOnly = true;
            this._paramsGrid.SelectionMode = System.Windows.Forms.DataGridViewSelectionMode.FullRowSelect;
            this._paramsGrid.ShowEditingIcon = false;
            this._paramsGrid.Size = new System.Drawing.Size(594, 352);
            this._paramsGrid.TabIndex = 0;
            // 
            // colCode
            // 
            this.colCode.AutoSizeMode = System.Windows.Forms.DataGridViewAutoSizeColumnMode.None;
            this.colCode.DataPropertyName = "Code";
            this.colCode.FillWeight = 80F;
            this.colCode.HeaderText = "Код";
            this.colCode.MaxInputLength = 20;
            this.colCode.MinimumWidth = 60;
            this.colCode.Name = "colCode";
            this.colCode.ReadOnly = true;
            this.colCode.Width = 80;
            // 
            // colMeaning
            // 
            this.colMeaning.DataPropertyName = "Meaning";
            this.colMeaning.HeaderText = "Смысл";
            this.colMeaning.Name = "colMeaning";
            this.colMeaning.ReadOnly = true;
            this.colMeaning.Resizable = System.Windows.Forms.DataGridViewTriState.True;
            this.colMeaning.Width = 67;
            // 
            // colNote
            // 
            this.colNote.DataPropertyName = "Note";
            this.colNote.HeaderText = "Примечание";
            this.colNote.Name = "colNote";
            this.colNote.ReadOnly = true;
            this.colNote.Resizable = System.Windows.Forms.DataGridViewTriState.True;
            this.colNote.Width = 95;
            // 
            // _statusLabel
            // 
            this._statusLabel.AutoSize = true;
            this._statusLabel.ForeColor = System.Drawing.SystemColors.GrayText;
            this._statusLabel.Location = new System.Drawing.Point(3, 342);
            this._statusLabel.Name = "_statusLabel";
            this._statusLabel.Size = new System.Drawing.Size(62, 13);
            this._statusLabel.TabIndex = 1;
            this._statusLabel.Text = "Записей: 0";
            this._statusLabel.TextAlign = System.Drawing.ContentAlignment.BottomLeft;
            // 
            // _btnRow
            // 
            this._btnRow.ColumnCount = 2;
            this._btnRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50F));
            this._btnRow.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50F));
            this._btnRow.Controls.Add(this._editButtonsPanel, 1, 0);
            this._btnRow.Dock = System.Windows.Forms.DockStyle.Fill;
            this._btnRow.Location = new System.Drawing.Point(13, 371);
            this._btnRow.Name = "_btnRow";
            this._btnRow.Padding = new System.Windows.Forms.Padding(4);
            this._btnRow.RowCount = 1;
            this._btnRow.RowStyles.Add(new System.Windows.Forms.RowStyle());
            this._btnRow.Size = new System.Drawing.Size(594, 36);
            this._btnRow.TabIndex = 1;
            // 
            // _editButtonsPanel
            // 
            this._editButtonsPanel.Controls.Add(this._btnClose);
            this._editButtonsPanel.Dock = System.Windows.Forms.DockStyle.Fill;
            this._editButtonsPanel.FlowDirection = System.Windows.Forms.FlowDirection.RightToLeft;
            this._editButtonsPanel.Location = new System.Drawing.Point(300, 5);
            this._editButtonsPanel.Margin = new System.Windows.Forms.Padding(3, 1, 3, 1);
            this._editButtonsPanel.Name = "_editButtonsPanel";
            this._editButtonsPanel.Size = new System.Drawing.Size(287, 26);
            this._editButtonsPanel.TabIndex = 0;
            this._editButtonsPanel.WrapContents = false;
            // 
            // _btnClose
            // 
            this._btnClose.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this._btnClose.Location = new System.Drawing.Point(193, 0);
            this._btnClose.Margin = new System.Windows.Forms.Padding(4, 0, 4, 0);
            this._btnClose.Name = "_btnClose";
            this._btnClose.Size = new System.Drawing.Size(90, 26);
            this._btnClose.TabIndex = 0;
            this._btnClose.Text = "Закрыть";
            this._btnClose.UseVisualStyleBackColor = true;
            this._btnClose.Click += new System.EventHandler(this._btnClose_Click);
            // 
            // VelumTemplateSettingsForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(620, 420);
            this.Controls.Add(this._rootLayout);
            this.Icon = ((System.Drawing.Icon)(resources.GetObject("$this.Icon")));
            this.MinimizeBox = false;
            this.Name = "VelumTemplateSettingsForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "Настройки шаблонов";
            this._rootLayout.ResumeLayout(false);
            this._gridPanel.ResumeLayout(false);
            this._gridPanel.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this._paramsGrid)).EndInit();
            this._btnRow.ResumeLayout(false);
            this._editButtonsPanel.ResumeLayout(false);
            this.ResumeLayout(false);

    }

    #endregion

    private System.Windows.Forms.TableLayoutPanel _rootLayout;
    private System.Windows.Forms.Panel _gridPanel;
    private System.Windows.Forms.DataGridView _paramsGrid;
    private System.Windows.Forms.DataGridViewTextBoxColumn colCode;
    private System.Windows.Forms.DataGridViewTextBoxColumn colMeaning;
    private System.Windows.Forms.DataGridViewTextBoxColumn colNote;
    private System.Windows.Forms.TableLayoutPanel _btnRow;
    private System.Windows.Forms.FlowLayoutPanel _editButtonsPanel;
    private System.Windows.Forms.Button _btnClose;
    private System.Windows.Forms.Label _statusLabel;
  }
}
