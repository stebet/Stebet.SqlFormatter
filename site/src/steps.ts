export type Settings = Record<string, string>;
export interface Step {
  key: string;
  title: string;
  description: string;
  sql: string;
  choices: Record<string, string>;
  initial: string;
  number?: { min: number; max: number; unit: string };
  context?: Settings;
  standard?: string;
}

// Short adaptations of AdventureWorks for comparing one rule at a time.
// The full preview combines these examples with the original Microsoft objects.
const products = `-- Products by color
Select Color, COUNT(*) as Total
from Production.Product
Where Color in ('Red', 'Blue')
Group by Color
having COUNT(*) > 5
Order by Total desc;
-- Product prices
Select Name, ListPrice
from Production.Product
Where Color = 'Black'
Order by ListPrice desc;`;

const functions = `-- Stock levels
select Sum(Quantity) as Units
from Production.ProductInventory
where LocationID = 6;
-- Price range
select min(ListPrice) as LowPrice
from Production.Product
where Color = 'Red';
select Max(ListPrice) as HighPrice
from Production.Product
where Color = 'Blue';`;

const stock = `Create table Stock (
  ProductID int not null,
  Quantity SmallInt,
  UnitCost DECIMAL(8,2),
  Code varchar(12)
);`;

const joins = `select p.Name, m.Name, c.Name
from Product p
join Model m on p.ModelID = m.ID
join Catalog c on m.CatalogID = c.ID
where p.Color = 'Blue'
order by p.Name;`;

const nested = `select Name from Product
where ID in (select ID from Stock where Quantity > 0);`;

const batch = `select 1;
go
select 2;
Go
select 3;`;
const variables = `declare @ProductID int = 707;
declare @LocationID int = 6;
select sum(Quantity) from Production.ProductInventory
where ProductID = @ProductID and LocationID = @LocationID;`;

const casing = { upper: 'Uppercase', lower: 'Lowercase', preserve: 'Preserve' };
const spacing = { true: 'Blank line', false: 'No blank line' };
const width = { min: 1, max: 256, unit: 'columns' };

function step(key: string, title: string, description: string, sql: string, choices: Step['choices'],
  extra: Partial<Pick<Step, 'initial' | 'number' | 'context' | 'standard'>> = {}): Step {
  return { key, title, description, sql, choices, initial: Object.keys(choices)[0], ...extra };
}

function threshold(key: string, title: string, subject: string, sql: string, length = 100) {
  return step(key, title, `Expand ${subject} at this length, or always use the expanded layout.`,
    sql, { [length]: `At ${length} characters`, 0: 'Always expand' },
    { initial: String(length), number: { min: 0, max: 2147483647, unit: 'characters' } });
}

export const steps = [
  step('sql_keyword_case', 'Keyword case', 'How should SQL keywords like SELECT, FROM and WHERE appear?', products, casing),
  step('sql_function_case', 'Function case', 'Choose how built-in functions like SUM, MIN and MAX appear.', functions, casing),
  step('sql_type_case', 'Data type case', 'Choose how data types appear in column definitions.', stock, casing, {
    context: { sql_ddl_collapse_length: '0' }
  }),
  step('sql_dialect', 'SQL dialect', 'Which syntax do your files use? Standard SQL skips the five SQL Server settings.',
    'select top 5 [Name], [ListPrice] from [Production].[Product] order by [ListPrice] desc;',
    { tsql: 'T-SQL · SQL Server', standard: 'Standard SQL' },
    { standard: 'select "Name", "ListPrice" from "Production"."Product" order by "ListPrice" desc fetch first 5 rows only;' }),
  step('sql_clause_alignment', 'Clause alignment', 'Align the first or last letters of clauses across a query.', products,
    { right: 'Right aligned', left: 'Left aligned' }),
  step('indent_style', 'Indentation style', 'Choose the characters used to indent a line. Dots mark spaces and arrows mark tabs.',
    joins, { space: 'Spaces', tab: 'Tabs' }),
  step('indent_size', 'Indent size', 'How far should each level move? One tab stop uses the tab width, which defaults to two columns.',
    nested, { 2: '2 columns', 4: '4 columns', tab: 'One tab stop' },
    { number: width, context: { sql_subquery_collapse_length: '0' } }),
  step('tab_width', 'Tab width', 'Choose how wide a tab appears. The built-in example uses tabs even if you indent with spaces.',
    nested, { '': 'Match indent size', 4: '4 columns', 8: '8 columns' },
    { initial: '', number: width, context: { sql_subquery_collapse_length: '0' } }),
  step('sql_join_indentation', 'Join indentation', 'Nest each join under the table it references or keep all joins at the same level.', joins,
    { scoped: 'Nested', flat: 'Flat' }),
  step('sql_join_condition_order', 'Join conditions', 'Put the new table’s column first in comparisons or keep the original order.', joins,
    { joined_first: 'Joined column first', preserve: 'Preserve order' }),
  step('max_line_length', 'Line width', 'Choose a target width for wrapping lists and clauses. Long individual items can exceed it.',
    'select ProductID, Name, Color, ListPrice, StandardCost, ProductModelID from Production.Product where ListPrice > 0 and Color is not null and ProductModelID is not null and SellEndDate is null and ProductLine is not null order by ListPrice desc;',
    { 120: '120 columns', 60: '60 columns', off: 'No limit' },
    { initial: '120', number: { ...width, max: 2147483647 } }),
  threshold('sql_dml_collapse_length', 'Statement layout', 'short statements',
    "select Name from Production.Product where Color = 'Red';", 75),
  threshold('sql_subquery_collapse_length', 'Subquery layout', 'nested queries',
    'select Name from Product where ProductID in (select ProductID from Stock where Quantity > 0);'),
  threshold('sql_parentheses_collapse_length', 'Parentheses', 'parenthesized expressions',
    'select (ListPrice - StandardCost) * 2 as Profit from Product;'),
  threshold('sql_ddl_collapse_length', 'Table definitions', 'table definitions', stock, 200),
  threshold('sql_case_collapse_length', 'CASE expressions', 'CASE expressions',
    "select case Status when 5 then 'Sent' else 'Open' end from Orders;"),
  threshold('sql_tsql_control_flow_collapse_length', 'Control flow', 'IF, WHILE and BEGIN blocks',
    'if @ret is null begin set @ret = 0; end;'),
  step('sql_tsql_declare_assignment_new_line', 'Variable assignments', 'Where should the assigned value start in a DECLARE statement?',
    variables, { true: 'On a new line', false: 'On the same line' }),
  step('sql_tsql_blank_line_after_variable_group', 'Variable spacing', 'Add a blank line after a group of variable declarations and assignments?',
    variables, spacing),
  step('sql_tsql_batch_separator_case', 'Batch separator case', 'Choose the spelling of GO between SQL Server batches.',
    batch, { '': 'Match keywords', ...casing }),
  step('sql_tsql_blank_line_after_go', 'Batch spacing', 'Add an empty line between GO and the next batch?', batch, spacing),
  step('end_of_line', 'Line endings', 'Choose a line ending or follow the first one in each file. Markers show invisible characters.',
    'select 1;\nselect 2;', { '': 'Auto', lf: 'LF · Unix', crlf: 'CRLF · Windows', cr: 'CR' }),
  step('insert_final_newline', 'Final newline', 'Should the last statement end with a line break? The marker shows the end of the file.',
    'select Name from Production.Product;', { true: 'Add newline', false: 'No newline' })
];

export function activeSteps(settings: Settings) {
  return steps.filter(s => settings.sql_dialect !== 'standard' || !s.key.startsWith('sql_tsql_'));
}

function example(step: Step, dialect: string) {
  return dialect === 'standard' && step.standard ? step.standard : step.sql;
}

// Empty choices derive their value from the file or from another setting.
export function options(settings: Settings): Settings {
  return Object.fromEntries(activeSteps(settings).filter(s => settings[s.key]).map(s => [s.key, settings[s.key]]));
}

export function comparison(step: Step, settings: Settings, value: string, customSql?: string) {
  const { key, context } = step;
  const { sql_dialect, sql_keyword_case, sql_function_case, sql_type_case } = settings;
  // Isolate layout rules in the short examples. Custom scripts use the complete profile.
  const values: Settings = customSql ? options(settings) :
    { sql_dialect, sql_keyword_case, sql_function_case, sql_type_case, ...context };
  if (!customSql && key === 'indent_size' && settings.tab_width) values.tab_width = settings.tab_width;
  if (!customSql && key === 'tab_width') {
    values.indent_style = 'tab';
    values.indent_size = value ? 'tab' : settings.indent_size;
  }
  if (value) values[key] = value;
  else delete values[key];
  return { sql: customSql ?? example(step, values.sql_dialect), values };
}

export function sample(settings: Settings, original: string) {
  const examples = activeSteps(settings).map(s => example(s, settings.sql_dialect));
  const sections = [...new Set(examples)];
  if (settings.sql_dialect === 'tsql') sections.push(original);
  return sections.join('\n\n');
}
