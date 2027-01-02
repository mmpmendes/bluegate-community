"""Independent fixed PostgreSQL 17 attribute revision oracle for fill fixtures."""
def exact_fill_attribute_revision(before,after):
    revised={'notnull','attrXmin','attrCtid'}
    required={'notnull','version','attrXmin','attrCtid','defaultOid','defXmin','defCtid','rawDefault','missing','hasMissing'}
    if not required<=before.keys() or before.keys()!=after.keys():return False
    if before['notnull'] is not False or after['notnull'] is not True:return False
    if not all(isinstance(v,str) and v for k in ('attrXmin','attrCtid','defXmin','defCtid') for v in (before[k],after[k])):return False
    if not isinstance(before['version'],list) or len(before['version'])!=1 or not before['version'][0].startswith('pg_attver='):return False
    return (before['attrXmin']!=after['attrXmin'] and before['attrCtid']!=after['attrCtid'] and
            {k:v for k,v in before.items() if k not in revised}=={k:v for k,v in after.items() if k not in revised})
